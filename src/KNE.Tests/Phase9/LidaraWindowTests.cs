// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using System.Windows.Controls;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Tests.Compatibility;
using KNE.Tests.Phase8;
using SDL;
using static SDL.SDL_EventType;
using Xunit;

namespace KNE.Tests.Phase9;

public sealed partial class LidaraPreviewTests
{
    private static async Task WaitFor(Func<bool> ready)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        while (!ready()) await Task.Delay(20, limit.Token);
    }

    private static Draw Label(SceneWindow window, string name) =>
        Assert.Single(window.Presented!.Plan.Commands,
            c => c.Paint is KNE.Graphics.Abstractions.Text text && text.Value == name);

    // The existing GL diagnostic hook copies the submitted back buffer in
    // top-down BGRA order. Keep readback out of the regular editor and tests.
    private static void Capture(SceneWindow window, string name)
    {
        if (window.Api != OutputMode.OpenGL || Environment.GetEnvironmentVariable("KNE_EDITOR_RENDER") is not { Length: > 0 } dir) return;
        var frame = window.Presented!;
        var device = typeof(SceneWindow).GetProperty("Device",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(window)!;
        var capture = device.GetType().GetProperty("Capture")!;
        byte[]? pixels = null;
        capture.SetValue(device, new Action<byte[]>(data => pixels = data));
        try { window.Present(frame); }
        finally { capture.SetValue(device, null); }
        Assert.NotNull(pixels);
        using var bitmap = new SkiaSharp.SKBitmap(frame.Width, frame.Height,
            SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Opaque);
        System.Runtime.InteropServices.Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
        using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name + ".png"), data.ToArray());
    }

    private static void Click(SceneWindow window, string name)
    {
        var label = Label(window, name);
        var frame = window.Presented!;
        var pixels = frame.Projection.Pixels(label.Bounds);
        int x = (int)(pixels.X + pixels.Width / 2), y = (int)(pixels.Y + pixels.Height / 2);
        Assert.InRange(x, 0, frame.Width - 1);
        Assert.InRange(y, 0, frame.Height - 1);
        var id = Id(window.NativeHandle);
        Push(id, SDL_EVENT_MOUSE_BUTTON_DOWN, x: x, y: y);
        Push(id, SDL_EVENT_MOUSE_BUTTON_UP, x: x, y: y);
    }

    [GpuTheory]
    [InlineData(OutputMode.Vulkan)]
    [InlineData(OutputMode.OpenGL)]
    public Task StandaloneControlsAndRecovery(OutputMode api) => LidaraPumpTests.OnVideoThread(async () =>
    {
        using var fixture = new TempProject();
        const string script = "function main()\n d(nil,'Первая реплика')\n d(nil,'Последняя реплика')\nend";
        string path = fixture.Write("game/scenes/main.krl", script);
        var project = await fixture.LoadAsync();
        var windows = new LidaraPreviewWindows(api, (p, s, scene) => p == project && s.FilePath == path && scene);
        var factory = windows.Factory();
        var selection = new EditorSelection(path, script, 2, null, false, "main", false);
        Assert.Null(factory.Standalone!(project, selection, false));
        var host = Assert.IsType<LidaraPreviewWindow>(factory.Standalone(project, selection, true));
        var receiver = host.Receiver;
        try
        {
            await host.OpenAsync();
            var scene = Assert.IsType<SceneTestSession>(host.Run.Scene);
            var first = host.Run.Current;
            Assert.Equal("Первая реплика", first!.Snapshot.Story.Text);
            Assert.Equal(api, receiver.Window.Api);
            Assert.Equal(1, windows.Displays.Count);
            await Task.Delay(180);
            foreach (int width in new[] { 1280, 640 })
            {
                var window = receiver.Window;
                int height = width == 1280 ? 784 : 480;
                double dpi = window.Metrics().DpiX;
                var size = window.Resize((int)Math.Round(width*dpi), (int)Math.Round(height*dpi));
                await WaitFor(() => window.View == size);
                Assert.Same(first.Snapshot, receiver.State!.Snapshot);
                var next = Label(window, "Следующий фрейм ›");
                Assert.True(next.Bounds.Y >= 720);
                Assert.True(next.Bounds.Y + next.Bounds.Height <= 784);
                Assert.Contains(window.Presented!.Plan.Commands, d =>
                    d.Paint is KNE.Graphics.Abstractions.Text t && t.Value.StartsWith("Изолированный тест сцены"));
                await Task.Delay(180);
                Capture(window, "scene-" + width);
            }
            Click(receiver.Window, "Следующий фрейм ›");
            await WaitFor(() => host.Run.Current?.Snapshot.Story.Text == "Последняя реплика");
            var last = host.Run.Current;
            Assert.True(scene.CanGoBack);
            var initial = receiver.Window;
            receiver.ReportLoss(initial, new("test", "surface", OutputLoss.Surface));
            Assert.Same(initial, receiver.Window);
            receiver.ReportLoss(initial, new("test", "device", OutputLoss.Device));
            Assert.NotSame(initial, receiver.Window);
            receiver.ReportLoss(initial, new("test", "late"));
            Assert.Same(scene, host.Run.Scene);
            Assert.Same(last!.Snapshot, receiver.State!.Snapshot);
            Assert.True(scene.CanGoBack);
            Click(receiver.Window, "Следующий фрейм ›");
            await WaitFor(() => scene.Completed && receiver.Window.Presented!.Plan.Commands
                .Any(d => d.Paint is KNE.Graphics.Abstractions.Text { Value: "Вернуться" }));
            Assert.Same(last, host.Run.Current);
            Capture(receiver.Window, "end");
            Click(receiver.Window, "Вернуться");
            await WaitFor(() => host.Run.Current != null && !scene.Completed);
            Assert.Equal("Последняя реплика", host.Run.Current!.Snapshot.Story.Text);
            Click(receiver.Window, "Следующий фрейм ›");
            await WaitFor(() => scene.Completed && receiver.Window.Presented!.Plan.Commands
                .Any(d => d.Paint is KNE.Graphics.Abstractions.Text { Value: "Вернуться" }));
            Click(receiver.Window, "Начать заново");
            await WaitFor(() => host.Run.Current?.Snapshot.Story.Text == "Первая реплика");
            Assert.False(scene.CanGoBack);
            Push(Id(receiver.Window.NativeHandle), SDL_EVENT_WINDOW_CLOSE_REQUESTED);
            await WaitFor(() => windows.Displays.Count == 0);
        }
        finally { await host.CloseAsync(); }
    });

    [GpuTheory]
    [InlineData(OutputMode.Vulkan)]
    [InlineData(OutputMode.OpenGL)]
    public Task TimerTriggerAndErrorStayInPreview(OutputMode mode) => LidaraPumpTests.OnVideoThread(async () =>
    {
        using var fixture = new TempProject();
        const string script = """
            function main()
                kne_pause(.2)
                kne_on_event('{"kind":"button","button":"next","once":true}',function() error("preview failure") end)
                d(nil, "После таймера")
                d(nil, "Не тот маршрут")
            end
            """;
        string path = fixture.Write("game/scenes/main.krl", script);
        var project = await fixture.LoadAsync();
        var displays = new PreviewDisplays();
        var selection = new EditorSelection(path, script, 2, null, false, "main", false);
        var host = new LidaraPreviewWindow(displays, project, selection, true, mode);
        try
        {
            await host.OpenAsync();
            var window = host.Receiver.Window;
            bool Shows(string text) => window.Presented?.Plan.Commands.Any(d =>
                d.Paint is KNE.Graphics.Abstractions.Text t && t.Value.Contains(text)) == true;
            await WaitFor(() => Shows("После таймера"));
            Click(window, "Следующий фрейм ›");
            await WaitFor(() => Shows("Закрыть"));
            Assert.True(Shows("preview failure"));
            Assert.False(Shows("Не тот маршрут"));
            Click(window, "Закрыть");
            await WaitFor(() => displays.Count == 0);
        }
        finally { await host.CloseAsync(); }
    });

    [GpuTheory]
    [InlineData(OutputMode.Vulkan)]
    [InlineData(OutputMode.OpenGL)]
    public Task EditorOpensNativeDraftAndCancelsOnlyPendingTab(OutputMode mode) => LidaraPumpTests.OnVideoThread(async () =>
    {
        using var copy = new CompatibilityProject("D");
        var project = await copy.LoadAsync();
        var original = File.ReadAllBytes(project.MainScenePath);
        var editor = new ScriptEditor();
        await editor.OpenAsync(project.Path, project.MainScenePath);
        editor.SelectGraphBlocks(["line101"]);
        var tabs = new TabControl { Items = { new TabItem(), new TabItem() }, SelectedIndex = 0 };
        var native = new LidaraPreviewWindows(mode, (_, _, _) => true);
        var factory = native.Factory();
        var views = new List<LidaraPreviewWindow>();
        var previews = new EditorPreviewFactory
        {
            Standalone = (p, s, test) =>
            {
                var host = Assert.IsType<LidaraPreviewWindow>(factory.Standalone!(p, s, test));
                views.Add(host);
                if (views.Count == 3)
                    _ = tabs.Dispatcher.InvokeAsync(() => tabs.SelectedIndex = 1);
                return host;
            }
        };
        var launcher = new EditorPreviewLauncher(tabs, _ => throw new InvalidOperationException("WPF window"), previews);
        try
        {
            Task Open(bool test) => launcher.OpenAsync(project, editor, test, "dark", () => tabs.SelectedIndex == 0, default);
            await Open(false);
            await Open(true);
            Assert.Equal(2, native.Displays.Count);
            await Open(false);
            Assert.Equal(3, views.Count);
            await views[2].CloseAsync();
            Assert.Null(views[2].Run.Current);
            Assert.Equal(2, native.Displays.Count);
            var frame = views[0];
            var scene = views[1];
            Assert.True(frame.Run.AwaitingAnswer);
            Capture(frame.Receiver.Window, "choice");
            Click(frame.Receiver.Window, "Середина");
            await WaitFor(() => frame.Run.Current?.Snapshot.Story.Identity?.BlockId == "line101");
            Assert.False(frame.Run.Current!.AllowChoices);
            Assert.Equal(2, scene.Receiver.State!.Answers.Length);
            Assert.True(launcher.HasWindows);
            await launcher.CloseAsync(project.Path);
            Assert.False(launcher.HasWindows);
            Assert.Equal(0, native.Displays.Count);
            Assert.Equal(original, File.ReadAllBytes(project.MainScenePath));
        }
        finally { await launcher.CloseAsync(); }
    });
}
#endif
