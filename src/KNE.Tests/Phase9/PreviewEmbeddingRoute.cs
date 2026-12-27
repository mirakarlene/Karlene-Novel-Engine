// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Backends;
using KNE.Graphics.Output;
using KNE.Tests.Compatibility;
using KNE.Tests.Phase8;
using Xunit;
using Image = System.Windows.Controls.Image;
using Rect = System.Windows.Rect;
using Point = System.Windows.Point;

namespace KNE.Tests.Phase9;

public sealed partial class PreviewEmbeddingTests
{
    private static readonly string? Folder = Environment.GetEnvironmentVariable("KNE_EMBEDDING_REPORT");

    private static void Log(string message)
    {
        if (Folder != null) File.AppendAllText(Path.Combine(Folder, "embedding.txt"), message + Environment.NewLine);
    }

    private static void Save(string name, BitmapSource source)
    {
        if (Folder == null) return;
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(source));
        using var stream = File.Create(Path.Combine(Folder, name + ".png"));
        png.Save(stream);
    }

    private static byte[] Freeze(Grid area, int w, int h, double scale)
    {
        var bitmap = new RenderTargetBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(area);
        var bytes = new byte[w * h * 4];
        bitmap.CopyPixels(bytes, w * 4, 0);
        // FramePlan uses premultiplied RGBA. Keep only the initial upload on
        // the CPU so the comparison is independent of the legacy shader cost.
        for (int i = 0; i < bytes.Length; i += 4)
            (bytes[i], bytes[i + 2], bytes[i + 3]) = (bytes[i + 2], bytes[i], 255);
        return bytes;
    }

    private static byte[] Bgra(byte[] rgba)
    {
        byte[] bytes = [.. rgba];
        for (int i = 0; i < bytes.Length; i += 4) (bytes[i], bytes[i+2]) = (bytes[i+2], bytes[i]);
        return bytes;
    }

    private static void Compare(string name, byte[] expected, byte[] actual, int w, int h)
    {
        Assert.Equal(expected.Length, actual.Length);
        int changed = 0, outside = 0, max = 0;
        var mask = new byte[w * h];
        for (int i = 0; i < mask.Length; i++)
        {
            int delta = 0;
            for (int c = 0; c < 4; c++)
                delta = Math.Max(delta, Math.Abs(expected[4*i+c] - actual[4*i+c]));
            if (delta > 0) changed++;
            if (delta > 1) outside++;
            max = Math.Max(max, delta);
            mask[i] = (byte)Math.Min(255, delta * 16);
        }
        Log($"{name} pixels={w}x{h} changed={changed} outside1={outside} max={max}");
        Save(name + "-diff", BitmapSource.Create(w,h,96,96,PixelFormats.Gray8,null,mask,w));
        Save(name, BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,actual,4*w));
        Assert.Equal(0, outside);
    }

    [EmbeddingTheory]
    [InlineData(1280, 800)]
    [InlineData(640, 480)]
    public Task ProjectCInExistingViewport(int width, int height) => RunProjectC(width, height, CompareEmbedding);

    private static Task RunProjectC(int width, int height, Func<SceneTestingWindow, Task> compare, int timeoutSeconds = 50)
        => LidaraPumpTests.OnVideoThread(async () =>
    {
        using var copy = new CompatibilityProject("C");
        var project = await copy.LoadAsync();
        var selection = new EditorSelection(project.MainScenePath, File.ReadAllText(project.MainScenePath),
            7, null, false, "main");
        var host = new SceneTestingWindow(project, selection, false)
        {
            ShowInTaskbar = Desktop, ShowActivated = Desktop, Left = Desktop ? 60 : -16000, Top = Desktop ? 60 : -16000,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        var surface = host.SceneSurface;
        try
        {
            if (Desktop)
            {
                var handle = new WindowInteropHelper(host).EnsureHandle();
                // DWM may animate a restore even after WindowFromPoint already
                // sees the final position. Disable transitions only on this HWND.
                int disable = 1;
                System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(handle, 3, ref disable, sizeof(int)));
            }
            host.Show();
            if (Desktop) host.Activate();
            await host.InitializeAsync();
            await PlayerTests.Until(() => surface.DialogueText.Text == "Инверсия");
            var shader = Assert.IsType<SceneShaderPresenter>(typeof(ScenePreview)
                .GetField("shaders", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(surface));
            await PlayerTests.Until(() => shader.RenderCount > 0);
            Assert.False(shader.Disabled);
            Assert.NotNull(surface.CharacterImage.Source);
            host.Width = width;
            host.Height = height;
            host.UpdateLayout();
            await Task.Delay(180);
            await compare(host);
        }
        finally { await host.CloseForProjectDeletionAsync(); }
    }, timeoutSeconds);

    private static async Task CompareEmbedding(SceneTestingWindow host)
    {
        var surface = host.SceneSurface;
        int width = (int)host.Width;
        var area = surface.ViewportContent;
        double scale = VisualTreeHelper.GetDpi(area).DpiScaleX;
        int w = (int)Math.Round(area.ActualWidth * scale), h = (int)Math.Round(area.ActualHeight * scale);
        // The same four logical corners must map to the real Viewbox,
        // including its margins. Check synthetic DPI separately from the
        // actual transform on the current monitor.
        var viewport = WpfScenePresentation.Viewport(surface.PreviewStage, area.RenderSize);
        foreach (var x in new[] { 0d, 1280d })
        foreach (var y in new[] { 0d, 720d })
        {
            var point = surface.PreviewStage.TranslatePoint(new Point(x,y), area);
            var actual = viewport.ToPixels(x,y);
            Assert.InRange(Math.Abs(point.X * scale - actual.X), 0, 1);
            Assert.InRange(Math.Abs(point.Y * scale - actual.Y), 0, 1);
            foreach (double ratio in new[] { 1d, 1.25, 1.5, 2 })
            {
                var test = viewport with { DpiX = ratio, DpiY = ratio };
                var origin = test.ToPixels(0,0);
                var projected = new Projection(origin.X, origin.Y, test.RasterScale, test.RasterScale);
                var position = projected.Logical(point.X * ratio, point.Y * ratio);
                Assert.InRange(Math.Abs(position.X-x) * test.RasterScale, 0, 1.5);
                Assert.InRange(Math.Abs(position.Y-y) * test.RasterScale, 0, 1.5);
            }
        }
        var source = Freeze(area, w, h, scale);
        Assert.True(source.Distinct().Count() > 64, "Missing control scene");
        var expected = Bgra(source);
        var frozen = BitmapSource.Create(w,h,96*scale,96*scale,PixelFormats.Bgra32,null,expected,w*4);
        frozen.Freeze();
        Save($"source-{width}", frozen);
        await CaptureHost(area, $"live-{width}");
        Log($"window={host.ActualWidth}x{host.ActualHeight} dpi={scale*96} area={w}x{h}");
        foreach (var api in new[] { OutputMode.Vulkan, OutputMode.OpenGL })
        {
            byte[] native = await Exercise(host, api, false, w, h, source, frozen);
            byte[] shared = await Exercise(host, api, true, w, h, source, frozen);
            Compare($"{width}-{api}-child", expected, native, w, h);
            Compare($"{width}-{api}-shared", expected, shared, w, h);
            Compare($"{width}-{api}-pair", native, shared, w, h);
            Assert.Same(host, Window.GetWindow(area));
        }
    }

    private static async Task<byte[]> Exercise(SceneTestingWindow host, OutputMode api, bool shared,
        int w, int h, byte[] pixels, BitmapSource frozen)
    {
        var area = host.SceneSurface.ViewportContent;
        var hwnd = new WindowInteropHelper(host).Handle;
        var initial = area.RenderSize;
        var target = shared ? Shared(api) : null;
        OutputDiagnostics probe = target != null ? target : new PreviewCapture(api);
        using var display = new SceneDisplay { Probe = probe };
        using var gpu = display.Open(api, "R05", w, h, default, [new(Source, w, h, pixels)], hidden: true);
        using var texture = target;
        using var child = shared ? null : new PreviewChild(gpu.NativeHandle);
        target?.Attach(hwnd, w, h);
        FrameworkElement view = child != null ? child :
            new Image { Source = target!.Image, Stretch = Stretch.Fill, SnapsToDevicePixels = true };
        view.Focusable = true;
        var key = $"{host.Width}-{api}-{(shared ? "shared" : "native")}";
        var frame = Frame(w, h);
        void Draw()
        {
            if (target == null) gpu.Present(frame);
            else target.Present(() => gpu.Present(frame));
        }

        area.Children.Add(view);
        try
        {
            area.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(initial, area.RenderSize);
            Assert.Equal(initial, view.RenderSize);
            if (child != null) Assert.Equal(hwnd, PreviewChild.GetParent(gpu.NativeHandle));
            Assert.Equal(w, (int)Math.Round(gpu.Metrics().Width * gpu.Metrics().DpiX));
            Assert.Equal(h, (int)Math.Round(gpu.Metrics().Height * gpu.Metrics().DpiY));
            byte[]? witness = null;
            if (child != null) gpu.Device.Capture = bytes => witness = bytes.ToArray();
            try { Draw(); }
            finally { gpu.Device.Capture = null; }
            witness ??= target!.ReadPixels();
            Log($"{key} {gpu.Device.Info.Adapter}");
            await CaptureHost(area, key + "-scene");
            await CheckHost(host, area, view, child, key);
            host.WindowState = System.Windows.WindowState.Minimized;
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            Assert.Equal(System.Windows.WindowState.Minimized, host.WindowState);
            host.WindowState = System.Windows.WindowState.Normal;
            if (Desktop) host.Activate();
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            host.UpdateLayout();
            Assert.Equal(initial, area.RenderSize);
            Assert.Equal(initial, view.RenderSize);
            Draw();
            if (Desktop)
            {
                await Task.Delay(600);
                CheckForeground(area);
            }
            if (target != null) Assert.Equal(witness, target.ReadPixels());
            Log($"{key} restored=true");
            if (Folder != null)
                await Measure(key, gpu, target, area, view, frozen, frame);
            return witness;
        }
        finally
        {
            area.Children.Remove(view);
            host.SceneEndOverlay.Visibility = Visibility.Collapsed;
            area.Clip = null;
        }
    }

    private static async Task CheckHost(SceneTestingWindow host, Grid area, FrameworkElement view,
        PreviewChild? child, string key)
    {
        var hwnd = new WindowInteropHelper(host).Handle;
        var root = (FrameworkElement)host.Content;
        var scale = VisualTreeHelper.GetDpi(area);
        bool ChildHit(Point p)
        {
            var client = area.TranslatePoint(p, root);
            var point = new System.Drawing.Point((int)Math.Round(client.X * scale.DpiScaleX),
                (int)Math.Round(client.Y * scale.DpiScaleY));
            return PreviewChild.ChildWindowFromPointEx(hwnd, point, 1) != hwnd;
        }

        foreach (double x in new[] { 2, area.ActualWidth-2 })
        foreach (double y in new[] { 2, area.ActualHeight-2 })
        {
            var p = new Point(x,y);
            Assert.Equal(child != null, ChildHit(p));
            // HwndHost input goes directly to the child HWND. The composed
            // image instead participates in the WPF visual tree.
            if (child == null) Assert.Same(view, area.InputHitTest(p));
        }
        Assert.False(ChildHit(new(10,area.ActualHeight+3)));
        area.Clip = new RectangleGeometry(new Rect(16, 16, area.ActualWidth-32, area.ActualHeight-32));
        area.UpdateLayout();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await CaptureHost(area, key + "-clip");
        bool leaks = ChildHit(new(3,3));
        Assert.Null(VisualTreeHelper.HitTest(area, new Point(3,3)));
        area.Clip = null;

        // Test a menu in the same visual tree. A separate popup HWND would
        // mask the airspace conflict affecting in-window editor overlays.
        var item = new MenuItem { Header = "Меню предпросмотра" };
        var menu = new Menu { Items = { item }, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center };
        bool invoked = false, menuBlocked;
        item.Click += (_, _) => invoked = true;
        area.Children.Add(menu);
        try
        {
            area.UpdateLayout();
            Point hit = item.TranslatePoint(new Point(item.ActualWidth/2, item.ActualHeight/2), area);
            Assert.True(menu.IsAncestorOf((DependencyObject)area.InputHitTest(hit)));
            await CaptureHost(area, key + "-menu");
            menuBlocked = ChildHit(hit);
            var menuPeer = UIElementAutomationPeer.CreatePeerForElement(item);
            Assert.NotNull(menuPeer);
            Assert.Equal("Меню предпросмотра", menuPeer.GetName());
            Assert.IsAssignableFrom<IInvokeProvider>(menuPeer.GetPattern(PatternInterface.Invoke)).Invoke();
            await PlayerTests.Until(() => invoked);
        }
        finally { area.Children.Remove(menu); }

        host.SceneEndOverlay.Visibility = Visibility.Visible;
        host.UpdateLayout();
        var button = host.RestartSceneButton;
        var peer = UIElementAutomationPeer.CreatePeerForElement(button);
        Assert.NotNull(peer);
        Assert.Equal("Начать заново", peer.GetName());
        Assert.IsAssignableFrom<IInvokeProvider>(peer.GetPattern(PatternInterface.Invoke));
        FocusManager.SetFocusedElement(host, button);
        Assert.Same(button, FocusManager.GetFocusedElement(host));
        var center = button.TranslatePoint(new Point(button.ActualWidth / 2,button.ActualHeight / 2), area);
        if (Desktop) Assert.True(button.Focus());
        await CaptureHost(area, key + "-end");
        if (Desktop) Assert.True(button.IsKeyboardFocused);
        bool covers = ChildHit(center);
        Log($"{key} clipLeak={leaks} menuBlocked={menuBlocked} overlayBlocked={covers} focus=logical UIA=Invoke");
        if (child == null) Assert.False(menuBlocked);
        if (child == null) { Assert.False(leaks); Assert.False(covers); }
        host.SceneEndOverlay.Visibility = Visibility.Collapsed;
        host.UpdateLayout();
    }

    [System.Runtime.InteropServices.DllImport("dwmapi")]
    private static extern int DwmFlush();

    private static async Task Measure(string key, SceneWindow gpu, PreviewTexture? target, Grid area,
        FrameworkElement view, BitmapSource frozen, DrawingFrame frame)
    {
        // Vary the same 16x16 physical pixels on both paths. A retained WPF
        // image does not have to upload the underlying scene for this edit.
        DrawingFrame Mark(uint color)
        {
            KNE.Graphics.Abstractions.Rect box = new(0,0,16,16);
            var draw = new Draw(box,box,new KNE.Graphics.Abstractions.Rectangle(color));
            return frame with { Plan = frame.Plan.WithCommands(frame.Plan.Commands.Add(draw)) };
        }

        var frames = new[] { Mark(0xff000000), Mark(0xffffffff) };
        var marker = new Border
        {
            Width = 16 / VisualTreeHelper.GetDpi(area).DpiScaleX, Height = 16 / VisualTreeHelper.GetDpi(area).DpiScaleY,
            VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left
        };
        var reference = new Grid { Children = { new Image { Source = frozen, Stretch = Stretch.Fill }, marker } };
        area.Children.Add(reference);
        try
        {
            if (Desktop)
            {
                view.Visibility = Visibility.Hidden;
                marker.Visibility = Visibility.Hidden;
                await CaptureHost(area, key + "-control");
                marker.Visibility = Visibility.Visible;
            }
            var samples = new List<string>();
            for (int pair = 0; pair < 5; pair++)
            for (int path = 0; path < 2; path++)
            {
                bool control = (pair + path) % 2 == 0;
                reference.Visibility = control ? Visibility.Visible : Visibility.Hidden;
                view.Visibility = control ? Visibility.Hidden : Visibility.Visible;
                area.UpdateLayout();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                if (Desktop) CheckForeground(area);
                for (int i = 0; i < 14; i++)
                {
                    var current = frames[i % 2];
                    void Submit() => gpu.Present(current);
                    int paints = (view as PreviewChild)?.Paints ?? 0;
                    long start = Stopwatch.GetTimestamp();
                    if (control) marker.Background = i % 2 == 0 ? Brushes.Black : Brushes.White;
                    else if (target != null) target.Present(Submit);
                    else Submit();
                    long returned = Stopwatch.GetTimestamp();
                    // A dispatcher turn and DWM boundary can include other
                    // windows. They do not prove this pixel reached a monitor.
                    await Dispatcher.Yield(DispatcherPriority.Loaded);
                    long dispatched = Stopwatch.GetTimestamp();
                    System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(DwmFlush());
                    long end = Stopwatch.GetTimestamp();
                    if (i < 2) continue;
                    samples.Add(FormattableString.Invariant($"{key} pair={pair} path={(control ? "WPF" : "GPU")} sample={i-2} returnMs={Stopwatch.GetElapsedTime(start,returned).TotalMilliseconds:F5} flushMs={Stopwatch.GetElapsedTime(start,end).TotalMilliseconds:F5} queueMs={Stopwatch.GetElapsedTime(returned,dispatched).TotalMilliseconds:F5} dwmMs={Stopwatch.GetElapsedTime(dispatched,end).TotalMilliseconds:F5} paints={((view as PreviewChild)?.Paints ?? 0)-paints}"));
                }
            }
            Log(string.Join(Environment.NewLine,samples));
            if (Desktop) await ObserveMarker(area, view, reference, marker, frames, gpu, target, key);
        }
        finally
        {
            view.Visibility = Visibility.Visible;
            area.Children.Remove(reference);
        }
    }
}
#endif
