// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RgbaFloat = Veldrid.RgbaFloat;

namespace KNE;

internal sealed record ShaderProgramFile(string Path, CompiledShaderGraph Program);

/// <summary>Loads only invoked shaders; retains snapshots until their scene content changes.</summary>
internal sealed class SceneShaderPresenter : IAsyncDisposable
{
    private readonly record struct WaveInput(BitmapSource Atlas, Rect Bounds, Color Color, bool CaptureForeground);
    private sealed record TargetGroup(FrameworkElement Target, CompiledShaderGraph[] Effects, bool Animated);
    private sealed class Surface(FrameworkElement target, Image output, Brush? originalMask)
    {
        internal readonly FrameworkElement Target = target;
        internal readonly Image Output = output;
        internal readonly Brush? OriginalMask = originalMask;
        internal RenderTargetBitmap? Capture;
        internal WriteableBitmap? BitmapOutput;
        internal long BitmapUsedAt;
        internal GraphicsTexture? Snapshot;
        internal WaveInput? Waves;
        internal DirectXShaderOutput? DirectX;
        internal bool HardwareOutput;
        internal long Revision = -1, RenderedRevision = -1;
        internal int Width, Height;
        internal double CaptureScale;
        internal Point Origin, ScreenSize;
        internal int AnimationStamp;
        internal bool DialogueChanged;
    }
    private readonly ProjectInfo project;
    private readonly FrameworkElement host;
    private readonly Func<CompiledShaderGraph, FrameworkElement?> resolve;
    private readonly Action<Exception> fail;
    private readonly Panel? waveLayer;
    private readonly Panel? sceneLayer;
    private readonly Func<double>? rasterScale;
    private readonly bool preferSharedOutput;
    private readonly DispatcherTimer timer;
    private readonly FramePacer pacer = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private double lastComposition = double.NegativeInfinity;
    private readonly Dictionary<FrameworkElement, Surface> surfaces = [];
    private readonly CancellationTokenSource lifetime = new();
    private readonly RoutedEventHandler contentChanged;
    private ShaderProgramFile[] programs = [];
    private FrameworkElement?[] resolvedTargets = [];
    private TargetGroup[] targetGroups = [];
    private string[] requested = [];
    private ShaderGpuSession? gpu;
    private Direct3D9SurfaceDevice? direct3D9;
    private bool disposed, disabled, busy;
    private int generation;
    private long contentRevision;
    private SceneVisuals? previousVisuals;
    private StoryFrame? previousStory;
    private RuntimeWindowSettings? previousWindow;
    private string[] previousOptions = [];
    private ChoiceOptionState[]? previousChoices;
    private static readonly IReadOnlyDictionary<string, string> EmptyTextMap = new Dictionary<string, string>();
    private IReadOnlyDictionary<string, string> previousScreenTexts = EmptyTextMap;
    private IReadOnlyDictionary<string, string> previousFonts = EmptyTextMap;
    private IInputElement? hovered;
    private Task activation = Task.CompletedTask;
    private Task shutdown = Task.CompletedTask;
    private Task? cleanup;
    internal bool Disabled => disabled;
    internal IEnumerable<string> ActiveProgramPaths => disabled ? [] : programs.Select(program => program.Path);
    internal int SurfaceCount => surfaces.Count;
    internal long Captures { get; private set; }
    internal long CaptureAllocations { get; private set; }
    internal long RenderCount { get; private set; }
    private readonly Func<StartupTrace?>? openingTrace;

    internal SceneShaderPresenter(ProjectInfo project, FrameworkElement host, Func<CompiledShaderGraph, FrameworkElement?> resolve,
        Action<Exception> fail, Panel? waveLayer = null, Panel? sceneLayer = null, Func<double>? rasterScale = null,
        bool preferSharedOutput = false, Func<StartupTrace?>? openingTrace = null)
    {
        this.project = project; this.host = host; this.resolve = resolve; this.fail = fail;
        this.waveLayer = waveLayer;
        this.sceneLayer = sceneLayer;
        this.rasterScale = rasterScale;
        this.preferSharedOutput = preferSharedOutput;
        this.openingTrace = openingTrace;
        timer = new DispatcherTimer(DispatcherPriority.Background, host.Dispatcher);
        timer.Tick += TimerTick;
        host.Loaded += Loaded; host.Unloaded += Unloaded;
        contentChanged = (_, _) => NotifyContentChanged();
        host.AddHandler(TextBoxBase.TextChangedEvent, contentChanged, true);
        host.PreviewMouseDown += InputChanged; host.MouseMove += HoverChanged;
    }
    internal static ShaderProgramFile[] LoadPrograms(ProjectInfo project, IEnumerable<string>? paths = null, StartupTrace? trace = null)
    {
        var result = new List<ShaderProgramFile>();
        string[] selected = (paths ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (selected.Length > 16) throw new InvalidDataException("Одновременно допускается не более 16 шейдеров.");
        foreach (string relative in selected)
        {
            string full = PathSafety.ResolveRelative(project.Path, relative);
            if (!ScriptDocument.IsShaderPath(full)) throw new InvalidDataException("Ожидается файл .kneshader.");
            if (!EngineLaunch.PluginsEnabled && EngineLaunch.IsPluginPath(relative)) continue;
            if (new FileInfo(full).Length > 2 * 1024 * 1024) throw new InvalidDataException("Шейдер больше 2 МБ.");
            try
            {
                using var shader = trace?.Stage("Шейдер «" + Path.GetFileName(full) + "»");
                string text;
                using (shader?.Children.Stage("Диск · чтение графа"))
                    text = File.ReadAllText(full);
                using var compiler = shader?.Children.Stage("Компиляция графа шейдера");
                var compiled = ShaderGraphCompiler.Compile(VisualScript.Parse(text), project.Path, full);
                // An unmodified texture needs no capture, native context, pipeline or framebuffer.
                if (!compiled.IsIdentity) result.Add(new(full, compiled));
            }
            catch (Exception error) when (error is not OutOfMemoryException) { throw new InvalidDataException(full + ": " + error.Message, error); }
        }
        return result.ToArray();
    }
    internal Task InitializeAsync() => Task.CompletedTask;
    internal Task SetActiveAsync(IEnumerable<string> paths)
    {
        if (disposed) return Task.CompletedTask;
        if (requested.SequenceEqual(paths, StringComparer.OrdinalIgnoreCase)) return activation;
        string[] next = paths.ToArray();
        requested = next;
        int version = ++generation;
        StopRendering(); Restore(); programs = []; resolvedTargets = []; targetGroups = [];
        activation = ActivateAsync(next, version);
        return activation;
    }
    private async Task ActivateAsync(string[] paths, int version)
    {
        try
        {
            // The player owns the optional startup trace. Resolve it at activation
            // because the same presenter outlives startup and is also used in previews.
            var trace = openingTrace?.Invoke();
            var loaded = paths.Length == 0 ? [] : await Task.Run(() => LoadPrograms(project, paths, trace), lifetime.Token);
            if (disposed || version != generation) return;
            programs = loaded; resolvedTargets = new FrameworkElement?[loaded.Length]; NotifyContentChanged();
            if (programs.Length == 0) ReleaseGpu();
            else if (host.IsLoaded && !disabled) StartRendering();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException) { if (!disposed && version == generation) { ReleaseGpu(); fail(error); } }
    }
    internal void NotifyContentChanged() => contentRevision++;
    internal void NotifyDialogueChanged(FrameworkElement text, FrameworkElement effects)
    {
        // Typewriter updates affect the WPF targets containing dialogue. Background
        // and sprite shaders can keep their existing snapshots while text is revealed.
        foreach (var surface in surfaces.Values)
        {
            var target = surface.Target;
            if (ReferenceEquals(target, text) || ReferenceEquals(target, effects) ||
                target.IsAncestorOf(text) || target.IsAncestorOf(effects))
                surface.DialogueChanged = true;
        }
    }
    internal void SetFrame(RuntimeWindowSettings window, SceneVisuals visuals, StoryFrame story)
    {
        if (programs.Length == 0) return;
        // Worker IPC creates new arrays even for unchanged frames. Compare their content,
        // while versioned UI styles and active shaders are handled by their own revisions.
        var normalizedVisuals = visuals with { AudioChannels = Array.Empty<AudioChannelState>(), UiConfigurations = Array.Empty<GameplayUiConfiguration>(), Shaders = Array.Empty<string>(), ShaderSuppressions = Array.Empty<string>(), ScreenTexts = EmptyTextMap, Fonts = EmptyTextMap };
        var normalizedStory = story with { Options = Array.Empty<string>(), ChoiceOptions = null, Triggers = Array.Empty<TriggerSettings>() };
        if (window != previousWindow || normalizedVisuals != previousVisuals || normalizedStory != previousStory ||
            !previousOptions.SequenceEqual(story.Options) || !(previousChoices ?? []).SequenceEqual(story.ChoiceOptions ?? []) ||
            !SameTextMap(previousScreenTexts, visuals.ScreenTexts) || !SameTextMap(previousFonts, visuals.Fonts))
        {
            NotifyContentChanged();
            previousWindow = window; previousVisuals = normalizedVisuals; previousStory = normalizedStory;
            previousOptions = story.Options.ToArray(); previousChoices = story.ChoiceOptions?.ToArray();
            previousScreenTexts = new Dictionary<string, string>(visuals.ScreenTexts);
            previousFonts = new Dictionary<string, string>(visuals.Fonts);
        }
    }
    private static bool SameTextMap(IReadOnlyDictionary<string, string> previous, IReadOnlyDictionary<string, string> current) =>
        previous.Count == current.Count && previous.All(pair => current.TryGetValue(pair.Key, out string? value) && value == pair.Value);
    private void InputChanged(object sender, System.Windows.Input.MouseEventArgs args) => NotifyContentChanged();
    private void HoverChanged(object sender, System.Windows.Input.MouseEventArgs args)
    {
        var current = System.Windows.Input.Mouse.DirectlyOver;
        if (!ReferenceEquals(current, hovered)) { hovered = current; NotifyContentChanged(); }
    }
    internal void SetScene(string? scene, string? function = null)
    {
        bool value = project.Engine.ScenePerformance.For(scene, function).HideShaders;
        if (value == disabled) return;
        disabled = value; NotifyContentChanged();
        if (disabled) { StopRendering(); Restore(); ReleaseGpu(); }
        else if (programs.Length > 0 && host.IsLoaded) StartRendering();
    }
    private void ReleaseGpu()
    {
        if (waveLayer?.Children.Count >= 2 && waveLayer.Children[1] is AnimatedBackground backdrop)
            backdrop.ReleaseShaderAtlas();
        direct3D9?.Dispose();
        direct3D9 = null;
        if (gpu is not { } old) return;
        gpu = null;
        shutdown = Task.WhenAll(shutdown, old.DisposeAsync().AsTask());
    }
    private void StartRendering()
    {
        if (timer.IsEnabled) return;
        pacer.Reset();
        lastComposition = double.NegativeInfinity;
        UpdateInterval();
        CompositionTarget.Rendering += CompositionTick;
        timer.Start();
    }
    private void StopRendering()
    {
        timer.Stop();
        CompositionTarget.Rendering -= CompositionTick;
    }
    private void UpdateInterval()
    {
        int fps = project.Engine.Performance.Graphics.MaxFps;
        var interval = FramePacer.PollInterval(fps);
        if (timer.Interval != interval) timer.Interval = interval;
    }
    private void Loaded(object sender, RoutedEventArgs args) { NotifyContentChanged(); if (programs.Length > 0 && !disposed && !disabled) StartRendering(); }
    private void Unloaded(object sender, RoutedEventArgs args) { StopRendering(); Restore(); ReleaseGpu(); }
    private static bool Live(DependencyObject target, ref HashCode values, Panel? omit)
    {
        if (ReferenceEquals(target, omit) || target is UIElement { IsVisible: false }) return false;
        // The atlas only moves when its phase changes. Duplicate composition callbacks
        // or a paused motion clock must not schedule another identical capture.
        if (target is AnimatedBackground background) values.Add(background.Phase);
        bool live = target is EffectTextPresenter { IsAnimating: true } || target is ChoiceOptionButton { IsAnimating: true };
        // WPF keeps completed HoldEnd clocks attached. Their presence alone must not
        // cause another capture forever: only changing animated values dirty the input.
        if (target is UIElement element)
        {
            if (element.HasAnimatedProperties || element.RenderTransform.HasAnimatedProperties)
            { values.Add(element.Opacity); values.Add(element.RenderSize); values.Add(element.RenderTransform.Value); }
            if (element is FrameworkElement { LayoutTransform.HasAnimatedProperties: true } framework) values.Add(framework.LayoutTransform.Value);
            if (element.Effect is System.Windows.Media.Effects.BlurEffect blur) values.Add(blur.Radius);
            if (element.Effect is System.Windows.Media.Effects.DropShadowEffect shadow)
            { values.Add(shadow.BlurRadius); values.Add(shadow.Color); values.Add(shadow.Direction); values.Add(shadow.Opacity); values.Add(shadow.ShadowDepth); }
            BrushStamp(element.OpacityMask, ref values);
        }
        if (target is Border border) { BrushStamp(border.Background, ref values); BrushStamp(border.BorderBrush, ref values); }
        if (target is Control control) { BrushStamp(control.Background, ref values); BrushStamp(control.Foreground, ref values); BrushStamp(control.BorderBrush, ref values); }
        if (target is Panel panel) BrushStamp(panel.Background, ref values);
        if (target is TextBlock text) BrushStamp(text.Foreground, ref values);
        if (target is System.Windows.Shapes.Shape shape) { BrushStamp(shape.Fill, ref values); BrushStamp(shape.Stroke, ref values); }
        int children = VisualTreeHelper.GetChildrenCount(target);
        for (int i = 0; i < children; i++) live |= Live(VisualTreeHelper.GetChild(target, i), ref values, omit);
        return live;
    }
    private static void BrushStamp(Brush? brush, ref HashCode values)
    {
        if (brush == null || brush.IsFrozen) return;
        if (brush.HasAnimatedProperties || brush.Transform.HasAnimatedProperties || brush.RelativeTransform.HasAnimatedProperties || brush is GradientBrush gradient && gradient.GradientStops.Any(stop => stop.HasAnimatedProperties))
        {
            values.Add(brush.Opacity); values.Add(brush.Transform.Value); values.Add(brush.RelativeTransform.Value);
            if (brush is SolidColorBrush solid) values.Add(solid.Color);
            if (brush is GradientBrush stops) foreach (var stop in stops.GradientStops) { values.Add(stop.Color); values.Add(stop.Offset); }
            if (brush is LinearGradientBrush linear) { values.Add(linear.StartPoint); values.Add(linear.EndPoint); }
            if (brush is RadialGradientBrush radial) { values.Add(radial.Center); values.Add(radial.GradientOrigin); values.Add(radial.RadiusX); values.Add(radial.RadiusY); }
        }
    }
    private void CompositionTick(object? sender, EventArgs args)
    {
        lastComposition = clock.Elapsed.TotalSeconds;
        RuntimeProfile.RecordResource("shader.tick", "composition", 0);
        if (project.Engine.Performance.Graphics.VSync) RenderFrame(lastComposition);
    }
    private void TimerTick(object? sender, EventArgs args)
    {
        UpdateInterval();
        double now = clock.Elapsed.TotalSeconds;
        // WPF can suspend composition callbacks when occluded. Keep animated
        // shader output alive in that case and when VSync has been turned off.
        if (!project.Engine.Performance.Graphics.VSync || now - lastComposition > Math.Max(.04, timer.Interval.TotalSeconds * 4))
        {
            RuntimeProfile.RecordResource("shader.tick", "timer", 0);
            RenderFrame(now);
        }
    }
    private TargetGroup[] ResolveTargetGroups()
    {
        bool changed = false;
        for (int i = 0; i < programs.Length; i++)
        {
            var target = resolve(programs[i].Program);
            if (target?.Parent is not Panel) target = null;
            if (ReferenceEquals(target, resolvedTargets[i])) continue;
            resolvedTargets[i] = target;
            changed = true;
        }
        if (!changed) return targetGroups;
        targetGroups = programs.Select((file, i) => (file.Program, Target: resolvedTargets[i]))
            .Where(item => item.Target != null).GroupBy(item => item.Target!)
            .Select(group => new TargetGroup(group.Key, group.Select(item => item.Program).ToArray(),
                group.Any(item => item.Program.Animated))).ToArray();
        foreach (var stale in surfaces.Keys.Where(target => !targetGroups.Any(group => group.Target == target)).ToArray()) Restore(stale);
        return targetGroups;
    }
    private async void RenderFrame(double now)
    {
        if (disposed || disabled || programs.Length == 0 || !host.IsLoaded || !host.IsVisible || Window.GetWindow(host)?.WindowState == WindowState.Minimized) return;
        if (busy || !pacer.ShouldRender(now, project.Engine.Performance.Graphics.MaxFps))
        {
            RuntimeProfile.RecordResource("shader.frame.deferred", busy ? "worker_busy" : "frame_cap", 0);
            return;
        }
        busy = true; int version = generation;
        try
        {
            double viewportScale = rasterScale?.Invoke() ?? 1;
            foreach (var group in ResolveTargetGroups())
            {
                var target = group.Target;
                if (!target.IsVisible || target.ActualWidth < 1 || target.ActualHeight < 1) { Restore(target); continue; }
                if (!surfaces.TryGetValue(target, out var surface))
                {
                    var output = new Image { IsHitTestVisible = false, Stretch = Stretch.Fill };
                    surface = new(target, output, target.OpacityMask); surfaces.Add(target, surface);
                    var parent = (Panel)target.Parent; parent.Children.Insert(parent.Children.IndexOf(target) + 1, output);
                }
                var image = surface.Output;
                image.Width = target.Width; image.Height = target.Height; image.MinWidth = target.MinWidth; image.MinHeight = target.MinHeight;
                image.HorizontalAlignment = target.HorizontalAlignment; image.VerticalAlignment = target.VerticalAlignment;
                image.Margin = target.Margin; image.RenderTransform = target.RenderTransform; image.RenderTransformOrigin = target.RenderTransformOrigin;
                Panel.SetZIndex(image, Panel.GetZIndex(target)); Grid.SetRow(image, Grid.GetRow(target)); Grid.SetColumn(image, Grid.GetColumn(target));
                Grid.SetRowSpan(image, Grid.GetRowSpan(target)); Grid.SetColumnSpan(image, Grid.GetColumnSpan(target));
                var settings = project.Engine.Performance.Graphics;
                nint monitor = 0;
                bool hardwareOutput = preferSharedOutput && settings.Api == "directx" && !GraphicsEnvironment.SoftwareOnly &&
                    RenderCapability.Tier > 0 && PresentationSource.FromVisual(host) is HwndSource
                    { Handle: not 0, CompositionTarget.RenderMode: not RenderMode.SoftwareOnly } source &&
                    (monitor = Direct3D9SurfaceDevice.FindMonitor(source.Handle)) != 0;
                bool outputChanged = surface.HardwareOutput != hardwareOutput;
                surface.HardwareOutput = hardwareOutput;
                if (!hardwareOutput && surface.DirectX is { } disabledOutput)
                {
                    surface.DirectX = null;
                    disabledOutput.Dispose();
                }
                double quality = settings.TextureQuality switch { "half" => .5, "quarter" => .25, _ => 1 };
                double scale = Math.Min(quality * viewportScale, Math.Min(2048 / target.ActualWidth, 2048 / target.ActualHeight));
                // Account for capture, upload, retained GPU surfaces and the returned bitmap together.
                scale = Math.Min(scale, Math.Sqrt(settings.CacheBudgetBytes / (target.ActualWidth * target.ActualHeight * 32)));
                int width = Math.Max(1, (int)(target.ActualWidth * scale)), height = Math.Max(1, (int)(target.ActualHeight * scale));
                var point = target.PointToScreen(new Point());
                var screenEnd = target.PointToScreen(new Point(target.ActualWidth, target.ActualHeight));
                var screenSize = new Point(screenEnd.X - point.X, screenEnd.Y - point.Y);
                var wave = ReadWaves(surface, width, height, settings.CacheBudgetBytes);
                var animation = new HashCode();
                bool needsCapture = wave?.CaptureForeground != false;
                bool live = needsCapture && Live(target, ref animation, wave != null ? waveLayer : null);
                int animationStamp = animation.ToHashCode();
                // RenderTargetBitmap stores DPI at float precision. Use the
                // requested scale to recognize a reusable bitmap at fractional DPI.
                bool allocateCapture = needsCapture && (surface.Capture == null || surface.Width != width ||
                    surface.Height != height || surface.CaptureScale != scale);
                bool captureChanged = surface.DialogueChanged || surface.Revision != contentRevision || surface.Width != width || surface.Height != height ||
                    allocateCapture || live || surface.AnimationStamp != animationStamp || (surface.Waves == null) != (wave == null);
                bool changed = captureChanged || surface.Waves != wave || outputChanged;
                if (!changed && surface.RenderedRevision == surface.Revision && surface.Origin == point && surface.ScreenSize == screenSize && !group.Animated) continue;
                if (!needsCapture)
                {
                    surface.Capture = null;
                    surface.Snapshot = null;
                }
                else if (captureChanged || surface.Snapshot == null)
                {
                    using var captureTiming = RuntimeProfile.Measure("shader.wpf.capture", bytes: (long)width * height * 4);
                    if (allocateCapture)
                    {
                        surface.Capture = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                        surface.CaptureScale = scale;
                        CaptureAllocations++;
                        RuntimeProfile.RecordResource("shader.wpf.capture.allocate", "", (long)width * height * 4);
                    }
                    var capture = surface.Capture!;
                    int byteCount = checked(width * height * 4);
                    var pixels = surface.Snapshot?.Pixels is { } previous && previous.Length == byteCount
                        ? previous : GC.AllocateUninitializedArray<byte>(byteCount);
                    target.SetCurrentValue(UIElement.OpacityMaskProperty, surface.OriginalMask);
                    var omitted = wave?.CaptureForeground == true ? waveLayer : null;
                    var omittedMask = omitted?.OpacityMask;
                    try
                    {
                        omitted?.SetCurrentValue(UIElement.OpacityMaskProperty, Brushes.Transparent);
                        using (RuntimeProfile.Measure("shader.wpf.clear")) capture.Clear();
                        using (RuntimeProfile.Measure("shader.wpf.rasterize")) capture.Render(target);
                        using (RuntimeProfile.Measure("shader.wpf.copy", bytes: byteCount)) capture.CopyPixels(pixels, width * 4, 0);
                        surface.Snapshot = GraphicsTextures.Snapshot(width, height, pixels, surface.Snapshot);
                        Captures++;
                    }
                    finally
                    {
                        omitted?.SetCurrentValue(UIElement.OpacityMaskProperty, omittedMask);
                        target.SetCurrentValue(UIElement.OpacityMaskProperty, image.Source == null ? surface.OriginalMask : Brushes.Transparent);
                    }
                }
                surface.Width = width; surface.Height = height; surface.Revision = contentRevision;
                surface.AnimationStamp = animationStamp; surface.Waves = wave;
                surface.DialogueChanged = false;
                gpu ??= new ShaderGpuSession(Window.GetWindow(host));
                var currentGpu = gpu;
                float seconds = (float)clock.Elapsed.TotalSeconds;
                var origin = new Vector2((float)point.X, (float)point.Y);
                var size = new Vector2((float)screenSize.X, (float)screenSize.Y);
                DirectXShaderOutput? shared = null;
                bool presented;
                try
                {
                    if (hardwareOutput)
                        shared = await AcquireSharedOutputAsync(surface, version);
                    if (disposed || disabled || version != generation || !ReferenceEquals(gpu, currentGpu)) return;
                    using var result = wave is { } input
                        ? await currentGpu.RenderPixelsAsync(WaveFrame(surface, input), true,
                            group.Effects, settings, seconds, origin, size, lifetime.Token, shared)
                        : await currentGpu.RenderPixelsAsync(surface.Snapshot!, group.Effects, settings, seconds, origin, lifetime.Token, size, shared);
                    if (disposed || disabled || version != generation || !ReferenceEquals(gpu, currentGpu)) return;
                    presented = result.SharedOutput ? PresentDirectX(image, shared!, monitor) : PresentPixels(surface, result);
                    if (result.SharedOutput && presented && surface.BitmapOutput != null &&
                        Stopwatch.GetElapsedTime(surface.BitmapUsedAt).TotalMilliseconds >= 500)
                        surface.BitmapOutput = null;
                    if (shared is { Rejected: true }) shared.Dispose();
                }
                finally { shared?.End(); }
                // Retry a lost front buffer via WriteableBitmap even when the effect is static.
                if (!presented) { surface.RenderedRevision = -1; continue; }
                RuntimeProfile.RecordResource("shader.frame.published", shared is { Rejected: false } && image.Source == shared.Image ? "d3dimage" : "bitmap",
                    (long)width * height * 4);
                RenderCount++; surface.RenderedRevision = surface.Revision;
                surface.Origin = point; surface.ScreenSize = screenSize;
                if (target.OpacityMask != Brushes.Transparent)
                    target.SetCurrentValue(UIElement.OpacityMaskProperty, Brushes.Transparent);
            }
        }
        catch (OperationCanceledException) when (disposed) { }
        catch (Exception error) when (!disposed) { StopRendering(); Restore(); ReleaseGpu(); fail(error); }
        finally { busy = false; }
    }

    private async ValueTask<DirectXShaderOutput?> AcquireSharedOutputAsync(Surface surface, int version)
    {
        var candidate = surface.DirectX ??= new(NotifyContentChanged);
        if (candidate.Rejected || !candidate.Image.IsFrontBufferAvailable)
        {
            RuntimeProfile.RecordResource("shader.wpf.buffer", candidate.Rejected ? "rejected" : "front_buffer_unavailable", 0);
            return null;
        }

        try
        {
            if (candidate.TryBegin()) return candidate;
            using var timing = RuntimeProfile.Measure("shader.wpf.buffer", "retry");
            // WPF can release the back buffer just after the composition callback. Yield
            // the dispatcher once, then use the bitmap if the compositor still owns it.
            await Task.Delay(TimeSpan.FromMilliseconds(1), lifetime.Token);
            if (disposed || disabled || version != generation || surface.DirectX != candidate) return null;
            if (candidate.Image.IsFrontBufferAvailable && candidate.TryBegin()) return candidate;
            RuntimeProfile.RecordResource("shader.wpf.buffer", "fallback", 0);
        }
        catch (Exception error) when (DirectXShaderOutput.CanFallback(error)) { candidate.Reject(error); candidate.Dispose(); }
        return null;
    }

    private bool PresentDirectX(Image output, DirectXShaderOutput shared, nint monitor)
    {
        using var timing = RuntimeProfile.Measure("shader.wpf.present", "directx.d3dimage");
        try
        {
            if (PresentationSource.FromVisual(host) is not HwndSource { Handle: not 0 } source) return false;
            if (direct3D9?.Monitor != monitor)
            {
                direct3D9?.Dispose();
                direct3D9 = null;
            }
            direct3D9 ??= new(source.Handle, monitor);
            if (!shared.TryPresent(direct3D9)) return false;
            if (!ReferenceEquals(output.Source, shared.Image)) output.Source = shared.Image;
            return true;
        }
        catch (Exception error) when (DirectXShaderOutput.CanFallback(error))
        {
            shared.Reject(error);
            return false;
        }
    }

    private static bool PresentPixels(Surface surface, GraphicsPixels pixels)
    {
        using var timing = RuntimeProfile.Measure("shader.wpf.present", pixels.Backend, (long)pixels.Width * pixels.Height * 4);
        var bitmap = surface.BitmapOutput;
        if (bitmap == null || bitmap.PixelWidth != pixels.Width || bitmap.PixelHeight != pixels.Height)
            surface.BitmapOutput = bitmap = new WriteableBitmap(pixels.Width, pixels.Height, 96, 96, PixelFormats.Pbgra32, null);
        // Preserve the last completed frame if WPF still holds this surface for composition.
        if (!bitmap.TryLock(new Duration(TimeSpan.Zero))) return false;
        try { bitmap.WritePixels(new Int32Rect(0, 0, pixels.Width, pixels.Height), pixels.Pixels, pixels.Width * 4, 0); }
        finally { bitmap.Unlock(); }
        if (!ReferenceEquals(surface.Output.Source, bitmap)) surface.Output.Source = bitmap;
        surface.BitmapUsedAt = Stopwatch.GetTimestamp();
        return true;
    }
    private WaveInput? ReadWaves(Surface surface, int width, int height, long budget)
    {
        // The player's simple background has a solid backing below the scrolling
        // atlas. A custom image, mask or other visual still uses the WPF snapshot.
        if (waveLayer == null || waveLayer.Background != null || waveLayer.Clip != null ||
            waveLayer.Opacity != 1 || surface.OriginalMask != null ||
            waveLayer.Children.Count != 4 ||
            waveLayer.Children[0] is not Border { IsVisible: true, Opacity: 1, OpacityMask: null, Background: SolidColorBrush { Opacity: 1 } brush } backing ||
            waveLayer.Children[1] is not AnimatedBackground backdrop ||
            !SameLayoutSize(backdrop.RenderSize, waveLayer.RenderSize) || !SameLayoutSize(backing.RenderSize, waveLayer.RenderSize) ||
            waveLayer.Children[2] is not Image defaultImage || (defaultImage.IsVisible && defaultImage.Source != null) ||
            waveLayer.Children[3] is not Image image || (image.IsVisible && image.Source != null))
            return null;

        bool captureForeground = surface.Target != waveLayer;
        if (captureForeground && (sceneLayer == null || surface.Target != sceneLayer ||
            sceneLayer.Background is not (null or SolidColorBrush { Color.A: 0 }) ||
            sceneLayer.Children.Count == 0 || sceneLayer.Children[0] is not Panel { Background: null, Clip: null } visuals ||
            visuals.Children.Count == 0 ||
            visuals.Children[0] != waveLayer || !visuals.RenderTransform.Value.IsIdentity ||
            visuals.Opacity != 1 || visuals.OpacityMask != null || visuals.Effect != null ||
            !SameLayoutSize(waveLayer.RenderSize, sceneLayer.RenderSize) || waveLayer.TranslatePoint(new Point(), sceneLayer) != new Point() ||
            programs.Any(file => file.Program.Target == "background")))
            return null;

        long atlasBudget = budget - 4 - (captureForeground ? (long)width * height * 4 : 0);
        return backdrop.TryGetWaveAtlas(width, height, atlasBudget, out var atlas, out var bounds)
            ? new(atlas!, bounds, brush.Color, captureForeground) : null;
    }
    private static bool SameLayoutSize(Size first, Size second)
    {
        // WPF can round equivalent layout dimensions differently at fractional
        // viewport scales. Real changes in size still require a WPF snapshot.
        const double layoutRoundoff = 1e-8;
        return Math.Abs(first.Width - second.Width) <= layoutRoundoff &&
            Math.Abs(first.Height - second.Height) <= layoutRoundoff;
    }
    private static Func<GraphicsFrame> WaveFrame(Surface surface, WaveInput input)
    {
        int width = surface.Width, height = surface.Height;
        var bounds = input.Bounds;
        bounds.Scale(width / surface.Target.ActualWidth, height / surface.Target.ActualHeight);
        var foreground = surface.Snapshot;
        var full = new Rect(0, 0, width, height);
        var color = input.Color;
        float Premultiply(byte channel) => ((channel * color.A + 127) / 255) / 255f;
        var clear = new RgbaFloat(Premultiply(color.R), Premultiply(color.G), Premultiply(color.B), color.A / 255f);
        return () => new(width, height, foreground == null
            ? [new(GraphicsTextures.Get(input.Atlas), bounds)]
            : [new(GraphicsTextures.Get(input.Atlas), bounds), new(foreground, full)]) { ClearColor = clear };
    }
    private void Restore(FrameworkElement target)
    {
        if (!surfaces.Remove(target, out var surface)) return;
        target.SetCurrentValue(UIElement.OpacityMaskProperty, surface.OriginalMask);
        if (surface.Output.Parent is Panel parent) parent.Children.Remove(surface.Output);
        surface.Output.Source = null;
        // A dispatcher retry may still be pending for the removed surface.
        var directX = surface.DirectX;
        surface.DirectX = null;
        directX?.Dispose();
        surface.Capture = null; surface.Snapshot = null;
    }
    private void Restore() { foreach (var target in surfaces.Keys.ToArray()) Restore(target); }
    public ValueTask DisposeAsync() => new(cleanup ??= DisposeCoreAsync());
    private async Task DisposeCoreAsync()
    {
        if (disposed) return; disposed = true; generation++; lifetime.Cancel(); StopRendering();
        timer.Tick -= TimerTick;
        host.Loaded -= Loaded; host.Unloaded -= Unloaded;
        host.RemoveHandler(TextBoxBase.TextChangedEvent, contentChanged);
        host.PreviewMouseDown -= InputChanged; host.MouseMove -= HoverChanged;
        Restore(); ReleaseGpu();
        await activation; await shutdown;
        lifetime.Dispose();
    }
}
