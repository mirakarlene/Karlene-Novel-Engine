// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace KNE;

/// <summary>Prepares an immutable snapshot per revision. Warm motion does not read back another frame.</summary>
internal sealed class GraphicsLayer : IDisposable
{
    private static long nextId;
    private readonly long id = Interlocked.Increment(ref nextId);
    private readonly FrameworkElement owner;
    private readonly Window host;
    private object? revision;
    private GraphicsSettings? settings;
    private bool pending, failed;
    private int generation;
    internal bool IsDisposed { get; private set; }
    internal SharedGraphicsWorker Worker { get; }
    internal BitmapSource? Bitmap { get; private set; }
    internal event Action? Released;
    internal GraphicsLayer(FrameworkElement owner, bool primary = true)
    {
        this.owner = owner; host = Window.GetWindow(owner) ?? throw new InvalidOperationException("Графическому слою нужно окно.");
        Worker = SharedGraphicsWorker.Acquire(host); owner.SetValue(GraphicsEnvironment.LayerProperty, this);
        owner.Unloaded += Unloaded; owner.IsVisibleChanged += VisibilityChanged; host.StateChanged += StateChanged;
    }
    internal bool TryGetBitmap(Func<GraphicsFrame> createFrame, object revision, out BitmapSource? bitmap)
    {
        bitmap = null;
        if (IsDisposed || !owner.IsLoaded || !owner.IsVisible || !host.IsVisible || host.WindowState == WindowState.Minimized) return false;
        var current = GraphicsEnvironment.ResolveSettings(owner);
        if (!Equals(this.revision, revision) || !SamePreparation(settings, current))
        { this.revision = revision; settings = current with { }; Invalidate(); }
        if (!failed && !pending && Bitmap == null)
        {
            int version = generation;
            try
            {
                var frame = createFrame();
                if ((long)frame.Width * frame.Height * 4 > current.CacheBudgetBytes) throw new InvalidOperationException("Подготовленный слой превышает лимит кэша; используется компоновка WPF.");
                pending = Worker.Enqueue(frame, current with { }, (pixels, error) => Complete(version, pixels, error),
                    () => version == Volatile.Read(ref generation));
            }
            catch (Exception error) when (error is not OutOfMemoryException) { Complete(version, null, error); }
        }
        bitmap = Bitmap; return bitmap != null;
    }
    private static bool SamePreparation(GraphicsSettings? a, GraphicsSettings b) => a != null &&
        a.Api == b.Api && a.RenderProxy == b.RenderProxy && a.SkiaBackend == b.SkiaBackend &&
        a.MsaaSamples == b.MsaaSamples && a.LimitResourceCache == b.LimitResourceCache && a.ResourceCacheLimitMb == b.ResourceCacheLimitMb;
    internal void InvalidateSettings() { if (!IsDisposed && !SamePreparation(settings, GraphicsEnvironment.ResolveSettings(owner))) { settings = null; Invalidate(); } }
    private void Invalidate() { Interlocked.Increment(ref generation); Bitmap = null; failed = false; GraphicsEnvironment.For(host).Remove(id); }
    private void Complete(int version, GraphicsPixels? pixels, Exception? error)
    {
        if (owner.Dispatcher.HasShutdownStarted) { pixels?.Dispose(); return; }
        var operation = owner.Dispatcher.BeginInvoke(new Action(() =>
        {
            using (pixels)
            {
                pending = false;
                if (IsDisposed) return;
                if (version != generation) { owner.InvalidateVisual(); return; }
                if (error != null)
                {
                    failed = true; string reason = error.GetBaseException().Message;
                    GraphicsEnvironment.For(host).Record(id, "WPF", 0, 0, 0, false, reason);
                    EngineDiagnostics.Trace("Подготовка графики", "Резерв WPF: " + reason);
                }
                else if (pixels != null)
                {
                    // Prepared atlases are immutable and can release their readback as
                    // soon as WIC has copied it. They never need a writable back buffer.
                    using var timing = RuntimeProfile.Measure("wpf.atlas.copy", pixels.Backend, (long)pixels.Width * pixels.Height * 4);
                    Bitmap = BitmapSource.Create(pixels.Width, pixels.Height, 96, 96,
                        PixelFormats.Pbgra32, null, pixels.Pixels, pixels.Width * 4);
                    Bitmap.Freeze();
                    var telemetry = GraphicsEnvironment.For(host); telemetry.Record(id, pixels.Backend, pixels.DrawCalls, 0, pixels.Milliseconds, false);
                    telemetry.PreparedBytes((long)pixels.Width * pixels.Height * 4);
                    if (pixels.Warning is { } warning && host is GameWindow game) game.ReportRendererFallback(warning);
                }
                owner.InvalidateVisual();
            }
        }));
        operation.Aborted += (_, _) => pixels?.Dispose();
        if (operation.Status == System.Windows.Threading.DispatcherOperationStatus.Aborted) pixels?.Dispose();
    }
    private void Unloaded(object sender, RoutedEventArgs args) => Dispose();
    private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) { if (!owner.IsVisible) Dispose(); }
    private void StateChanged(object? sender, EventArgs args) { if (host.WindowState == WindowState.Minimized) Dispose(); }
    public void Dispose()
    {
        if (IsDisposed) return; IsDisposed = true; Interlocked.Increment(ref generation); Bitmap = null; revision = null; settings = null;
        owner.Unloaded -= Unloaded; owner.IsVisibleChanged -= VisibilityChanged; host.StateChanged -= StateChanged;
        if (ReferenceEquals(owner.GetValue(GraphicsEnvironment.LayerProperty), this)) owner.ClearValue(GraphicsEnvironment.LayerProperty);
        GraphicsEnvironment.For(host).Remove(id); Worker.Release(); Released?.Invoke(); Released = null;
    }
}

/// <summary>Shares one native context between layers of a window; the last release terminates its worker.</summary>
internal sealed class SharedGraphicsWorker
{
    private sealed record Job(GraphicsSettings? Settings, Action<GraphicsPixels?, Exception?> Complete,
        GraphicsFrame? Frame = null, Func<NativeGraphicsRenderer, GraphicsPixels>? RenderShaders = null, Func<bool>? IsCurrent = null)
    {
        internal long QueuedAt { get; } = Stopwatch.GetTimestamp();
    }
    private static readonly ConditionalWeakTable<Window, SharedGraphicsWorker> workers = new();
    private static readonly object workerLock = new();
    private readonly BlockingCollection<Job> jobs = new(8);
    private int references;
    private volatile bool released;
    private readonly TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal Thread WorkerThread { get; }
    private readonly Func<StartupTrace?>? startup;
    private SharedGraphicsWorker(Func<StartupTrace?>? startup = null)
    {
        this.startup = startup;
        WorkerThread = new Thread(Work) { IsBackground = true, Name = "KNE shared graphics preparation" }; WorkerThread.Start();
    }
    internal static SharedGraphicsWorker Acquire(Window window)
    {
        lock (workerLock)
        {
            if (!workers.TryGetValue(window, out var worker) || worker.released)
            {
                workers.Remove(window);
                worker = new(window is GameWindow game ? () => game.OpeningTrace : null);
                workers.Add(window, worker);
            }
            worker.references++; return worker;
        }
    }
    internal static SharedGraphicsWorker CreateStandalone() => new() { references = 1 };
    internal bool Enqueue(GraphicsFrame frame, GraphicsSettings settings, Action<GraphicsPixels?, Exception?> complete, Func<bool>? isCurrent = null) =>
        !released && jobs.TryAdd(new(settings, complete, Frame: frame, IsCurrent: isCurrent));
    internal Task<GraphicsPixels> RenderShadersAsync(Func<GraphicsFrame> source, bool composite, CompiledShaderGraph[] programs,
        GraphicsSettings settings, float seconds, Vector2 origin, Vector2 screenSize, CancellationToken token, DirectXShaderOutput? output = null)
    {
        var completion = new TaskCompletionSource<GraphicsPixels>(TaskCreationOptions.RunContinuationsAsynchronously);
        GraphicsPixels Render(NativeGraphicsRenderer renderer)
        {
            token.ThrowIfCancellationRequested();
            var frame = source();
            return composite ? renderer.RenderCompositeChain(frame, programs, seconds, origin, screenSize, output)
                : renderer.RenderChain(frame, programs, seconds, origin, screenSize, output);
        }
        void Complete(GraphicsPixels? pixels, Exception? error)
        {
            if (error != null) completion.TrySetException(error);
            else if (token.IsCancellationRequested) { pixels?.Dispose(); completion.TrySetCanceled(token); }
            else completion.TrySetResult(pixels!);
        }
        if (released || !jobs.TryAdd(new(settings, Complete, RenderShaders: Render))) throw new InvalidOperationException("Очередь рендера занята или закрыта.");
        return completion.Task;
    }
    internal void Release() { lock (workerLock) { if (--references == 0) { released = true; jobs.CompleteAdding(); } } }
    internal Task ReleaseAsync() { Release(); return released ? stopped.Task : Task.CompletedTask; }
    internal async Task ReleaseShaderAsync()
    {
        try
        {
            var trimmed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!released && jobs.TryAdd(new(null, (_, error) => { if (error == null) trimmed.TrySetResult(); else trimmed.TrySetException(error); })))
                await trimmed.Task.ConfigureAwait(false);
        }
        finally { await ReleaseAsync().ConfigureAwait(false); }
    }
    private void Work()
    {
        NativeGraphicsRenderer? renderer = null; string? api = null;
        IGameLayerRenderer? layerRenderer = null;
        (string Proxy, string Backend, int Samples, long Budget)? layerSettings = null;
        string? unavailable = null;
        bool renderedShaders = false;
        const int surfaceIdleMilliseconds = 2000;
        bool surfaceMayBeInUse = false;
        try
        {
            while (!jobs.IsCompleted)
            {
                if (!jobs.TryTake(out var job, surfaceMayBeInUse ? surfaceIdleMilliseconds : Timeout.Infinite))
                {
                    if (jobs.IsCompleted) break;
                    // WPF can compose a frozen atlas for minutes without a new render job.
                    // Reclaim its offscreen render targets while keeping the backend ready.
                    surfaceMayBeInUse = false;
                    try { layerRenderer?.ReleaseIdleSurface(); renderer?.ReleaseIdleSurface(); }
                    catch (Exception error) when (error is not OutOfMemoryException)
                    {
                        EngineDiagnostics.Trace("Графические буферы", error.GetBaseException().Message);
                    }
                    continue;
                }
                if (released) { job.Complete(null, new OperationCanceledException("Графическое окно закрыто.")); break; }
                if (job.IsCurrent?.Invoke() == false) { job.Complete(null, null); continue; }
                GraphicsPixels? result = null; Exception? failure = null;
                string? warning = null;
                try
                {
                    if (job.Settings is not { } settings) { renderer?.ReleasePreparationResources(); job.Complete(null, null); continue; }
                    string jobKind = job.RenderShaders == null ? "atlas" : "shader";
                    RuntimeProfile.RecordElapsed("graphics.queue", jobKind, job.QueuedAt);
                    using var timing = RuntimeProfile.Measure("graphics.render", jobKind);
                    surfaceMayBeInUse = true;
                    if (job.Frame is { } frame)
                    {
                        if (GraphicsEnvironment.SoftwareOnly)
                            settings = settings with { RenderProxy = "skia", SkiaBackend = "cpu" };

                        var selection = (settings.RenderProxy, settings.SkiaBackend, settings.MsaaSamples, settings.CacheBudgetBytes);
                        if (layerSettings != selection)
                        {
                            layerRenderer?.Dispose();
                            layerRenderer = null; unavailable = null; layerSettings = selection;
                        }
                        warning = unavailable;
                        if (settings.RenderProxy != "veldrid" && unavailable == null)
                        {
                            try
                            {
                                bool firstRender = layerRenderer == null;
                                using var backend = firstRender ? startup?.Invoke()?.Stage(settings.RenderProxy == "imgui" ? "ImGui.NET · первый слой" : "SkiaSharp · первый слой") : null;
                                if (firstRender)
                                {
                                    using var creation = backend?.Children.Stage("Создание рендера и нативных ресурсов");
                                    layerRenderer = settings.RenderProxy == "imgui" ? new ImGuiLayerRenderer() : new SkiaLayerRenderer(settings.SkiaBackend == "opengl", creation?.Children);
                                }
                                using var raster = backend?.Children.Stage("Растеризация и вывод первого кадра слоя");
                                result = layerRenderer!.Render(frame, settings.MsaaSamples, settings.CacheBudgetBytes);
                            }
                            catch (Exception error) when (error is not OutOfMemoryException)
                            {
                                string label = ProjectPerformanceSettings.RenderProxies.Single(option => option.Value == settings.RenderProxy).Label;
                                warning = $"{label} недоступен. Резервный рендер Veldrid. {error.GetBaseException().Message}";
                                if (layerRenderer == null) unavailable = warning;
                                layerRenderer?.Dispose(); layerRenderer = null;
                            }
                        }
                    }
                    if (result == null)
                    {
                        if (api != settings.Api)
                        {
                            using var deviceTiming = RuntimeProfile.Measure("graphics.device.create", settings.Api);
                            using var backend = startup?.Invoke()?.Stage("Veldrid · создание графического устройства");
                            renderer?.Dispose();
                            renderer = null;
                            renderer = NativeGraphicsRenderer.Create(settings.Api, false);
                            if (backend != null) backend.Detail = renderer.Backend;
                            api = settings.Api;
                            renderedShaders = false;
                        }
                        renderer!.SetCacheBudget(settings.CacheBudgetBytes);
                        if (job.RenderShaders is { } renderShaders)
                        {
                            using var shaders = renderedShaders ? null : startup?.Invoke()?.Stage("Veldrid / SPIR-V · первый проход шейдеров");
                            result = renderShaders(renderer);
                            renderedShaders = true;
                        }
                        else
                        {
                            result = renderer.Render(job.Frame!, settings.MsaaSamples);
                            result.Warning = warning;
                            if (result.TrackedGpuBytes > settings.CacheBudgetBytes)
                                renderer.ReleasePreparationResources();
                        }
                    }
                    RuntimeProfile.RecordResource("graphics.gpu.resources", result.Backend, result.TrackedGpuBytes);
                }
                catch (OperationCanceledException error) { result?.Dispose(); result = null; failure = error; }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    result?.Dispose(); result = null;
                    failure = job.Frame != null && warning != null ? new InvalidOperationException(warning + " " + error.Message) : error;
                    renderer?.Dispose(); renderer = null; api = null;
                }
                job.Complete(result, failure);
            }
        }
        finally
        {
            layerRenderer?.Dispose();
            renderer?.Dispose();
            while (jobs.TryTake(out var abandoned)) abandoned.Complete(null, new OperationCanceledException("Графическое окно закрыто."));
            jobs.Dispose(); stopped.TrySetResult();
        }
    }
}
