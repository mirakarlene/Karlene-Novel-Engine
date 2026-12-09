// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;
using Xunit.Abstractions;

namespace KNE.Tests;

public sealed class WavePostProcessingTests(ITestOutputHelper output)
{
    [GpuTheory]
    [InlineData("directx")]
    [InlineData("opengl")]
    [InlineData("vulkan")]
    public void CompositeChain_KeepsLayerOrderAndReadsBackOnlyTheFinalResult(string api)
    {
        using var renderer = NativeGraphicsRenderer.Create(api, false);
        var graph = Negative("scene");
        var program = ShaderGraphCompiler.Compile(graph, AppContext.BaseDirectory);
        var full = new Rect(0, 0, 64, 32);
        var frame = new GraphicsFrame(64, 32,
        [
            new(new GraphicsTexture(1, 1, 1, [20, 40, 80, 255]), full),
            new(new GraphicsTexture(2, 1, 1, [0, 128, 0, 128]), new Rect(-10, 0, 48, 24)),
            new(new GraphicsTexture(3, 1, 1, [200, 20, 0, 255]), new Rect(0, 0, 15, 7))
        ]);
        Assert.Equal(0, renderer.ShaderVariantCount);
        using var filtered = renderer.RenderChain(new(64, 32, [frame.Sprites[0]]), [program]);
        Assert.Equal(1, renderer.ShaderVariantCount);
        using var composed = renderer.Render(frame, 0);
        Assert.Equal(2, renderer.ShaderVariantCount);
        using var expected = renderer.RenderChain(new(64, 32, [new(new GraphicsTexture(4, 64, 32, composed.Pixels), full)]), [program]);
        int before = renderer.Readbacks;
        using var actual = renderer.RenderCompositeChain(frame, [program], 0, default, default);
        Assert.Equal(4, actual.DrawCalls);
        Assert.Equal(before + 1, renderer.Readbacks);
        Assert.Equal(expected.Pixels, actual.Pixels);

        var clearedFrame = frame with
        {
            Sprites = frame.Sprites.Skip(1).ToArray(),
            ClearColor = new(80 / 255f, 40 / 255f, 20 / 255f, 1)
        };
        using var cleared = renderer.RenderCompositeChain(clearedFrame, [program], 0, default, default);
        Assert.Equal(3, cleared.DrawCalls);
        Assert.Equal(before + 2, renderer.Readbacks);
        Assert.Equal(expected.Pixels, cleared.Pixels);
    }

    [GpuTheory]
    [InlineData("directx", "original", "background", true)]
    [InlineData("directx", "original", "scene", true)]
    [InlineData("directx", "half", "background", false)]
    public async Task GameWindow_WavesWithNegativeKeepUpdatingAndReuseTheirAtlas(string api, string quality, string target, bool vSync)
    {
        using var fixture = new TempProject();
        const string shader = "game/shaders/negative.kneshader";
        fixture.Write(shader, Negative(target).Serialize());
        fixture.Write("game/scenes/main.krl", $"function main() set_text_speed(0); d(nil, 'waves'); apply_shader('{shader}'); d(nil, 'negative') end");
        await PerformanceSettingsStore.SaveProjectAsync(fixture.ProjectPath, new()
        {
            Preloading = false,
            Graphics = new() { Api = api, MaxFps = 60, TextureQuality = quality, VSync = vSync }
        });
        var project = await fixture.LoadAsync();
        project.Engine.Window.Width = 1920;
        project.Engine.Window.Height = 1080;
        project.Engine.Game.MainMenu = false;
        project.Engine.Theme.Pattern = true;
        project.Engine.Theme.PatternStyle = "waves";
        project.Engine.Theme.AnimationEnabled = true;
        fixture.Write("engine/window.json", JsonSerializer.Serialize(project.Engine.Window, EngineSettings.JsonOptions));
        fixture.Write("engine/theme.json", JsonSerializer.Serialize(project.Engine.Theme, EngineSettings.JsonOptions));
        await WorkspaceTabsTests.Sta(async () =>
        {
            bool profiling = Environment.GetEnvironmentVariable("KNE_WAVE_PROFILE") == "1";
            bool exercisePresentationModes = quality == "original" && target == "background" && vSync;
            var window = new GameWindow(project)
            {
                ShowInTaskbar = false, ShowActivated = profiling, Topmost = profiling || exercisePresentationModes, WindowStartupLocation = WindowStartupLocation.Manual,
                Left = profiling || exercisePresentationModes ? 0 : -10000,
                Top = profiling || exercisePresentationModes ? 0 : -10000,
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize
            };
            var backdrop = WorkspaceTabsTests.Find<AnimatedBackground>(window, "AnimatedBackdrop");
            var targetLayer = WorkspaceTabsTests.Find<Grid>(window, target == "scene" ? "SceneArea" : "ShaderBackgroundLayer");
            var telemetry = GraphicsEnvironment.For(window);
            var presenter = (SceneShaderPresenter)typeof(GameWindow).GetField("shaders", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            int compositionFrames = 0;
            void Count(object? _, EventArgs args) => compositionFrames++;
            CompositionTarget.Rendering += Count;
            try
            {
                window.Show();
                await Until(() => backdrop.IsAnimating && backdrop.GetValue(GraphicsEnvironment.LayerProperty) is GraphicsLayer { Bitmap: not null } &&
                    WorkspaceTabsTests.Find<TextBlock>(window, "DialogueText").Text == "waves");
                var layer = Assert.IsType<GraphicsLayer>(backdrop.GetValue(GraphicsEnvironment.LayerProperty));
                var atlas = Assert.IsAssignableFrom<System.Windows.Media.Imaging.BitmapSource>(layer.Bitmap);
                Assert.True(atlas.IsFrozen);
                var warm = await Sample();
                long prepared = telemetry.PreparationCount;
                long before = presenter.RenderCount;
                await window.ContinueDialogueAsync();
                var errorOverlay = WorkspaceTabsTests.Find<Border>(window, "StartupErrorOverlay");
                await Until(() => presenter.RenderCount >= before + 3 || errorOverlay.IsVisible);
                Assert.False(errorOverlay.IsVisible, WorkspaceTabsTests.Find<TextBox>(window, "StartupErrorMessage").Text);
                var timer = (System.Windows.Threading.DispatcherTimer)typeof(SceneShaderPresenter)
                    .GetField("timer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(presenter)!;
                Assert.Equal(FramePacer.PollInterval(60), timer.Interval);
                var outputImage = ((Panel)targetLayer.Parent).Children.OfType<Image>().Single(image => image.Source != null);
                var originalOutput = outputImage.Source;
                var originalSize = PixelSize(originalOutput);
                long captures = presenter.Captures;
                var filtered = await Sample();
                Assert.True(presenter.RenderCount > before + 3);
                Assert.Equal(captures, presenter.Captures);
                Assert.Same(atlas, layer.Bitmap);
                Assert.Equal(prepared, telemetry.PreparationCount);
                // The runtime can switch sources when composition briefly owns the shared surface.
                Assert.Equal(originalSize, PixelSize(outputImage.Source));
                output.WriteLine($"{api}/{quality}/{target}: target {targetLayer.ActualWidth:F0}×{targetLayer.ActualHeight:F0}, output {outputImage.Source.Width:F0}×{outputImage.Source.Height:F0}, atlas {atlas.PixelWidth}×{atlas.PixelHeight}, composition {warm.Composition:F1} -> {filtered.Composition:F1} fps, effect {filtered.Effect:F1} fps, WPF recaptures {presenter.Captures - captures}");

                window.Width = 1024;
                window.Height = 768;
                await Until(() => PixelSize(outputImage.Source).Width < originalSize.Width);
                var resized = PixelSize(outputImage.Source);
                double dpi = VisualTreeHelper.GetDpi(targetLayer).DpiScaleX;
                double textureScale = quality == "half" ? 0.5 : 1;
                var client = ((FrameworkElement)window.Content).RenderSize;
                double viewportScale = Math.Min(client.Width / 1280, client.Height / 720);
                Assert.Equal(1280, targetLayer.ActualWidth);
                Assert.Equal(720, targetLayer.ActualHeight);
                Assert.InRange(1280 * viewportScale * dpi * textureScale - resized.Width, 0, 1);
                Assert.InRange(720 * viewportScale * dpi * textureScale - resized.Height, 0, 1);
                await Until(() => !ReferenceEquals(atlas, layer.Bitmap));

                if (exercisePresentationModes && RenderCapability.Tier > 0)
                {
                    await Until(() => outputImage.Source is D3DImage);
                    var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
                    // Force software composition while the effect is live, then restore hardware presentation.
                    source.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
                    await Until(() => outputImage.Source is WriteableBitmap);
                    Assert.Equal(resized, PixelSize(outputImage.Source));
                    source.CompositionTarget.RenderMode = RenderMode.Default;
                    await Until(() => outputImage.Source is D3DImage);
                    Assert.Equal(resized, PixelSize(outputImage.Source));
                }
            }
            finally
            {
                CompositionTarget.Rendering -= Count;
                await window.CloseForProjectDeletionAsync();
            }

            async Task<(double Composition, double Effect)> Sample()
            {
                int initialComposition = compositionFrames;
                long initialEffects = presenter.RenderCount;
                var elapsed = Stopwatch.StartNew();
                await Task.Delay(1500);
                return ((compositionFrames - initialComposition) / elapsed.Elapsed.TotalSeconds,
                    (presenter.RenderCount - initialEffects) / elapsed.Elapsed.TotalSeconds);
            }
        });
    }

    [GpuTheory]
    [InlineData("background", 0)]
    [InlineData("scene", 1)]
    public async Task GameWindow_AutoKeepsWavesInWpfUntilFirstShaderAndReusesTheWaveInput(string target, int expectedCaptures)
    {
        using var fixture = new TempProject();
        const string shader = "game/shaders/lazy-negative.kneshader";
        fixture.Write(shader, Negative(target).Serialize());
        fixture.Write("game/scenes/main.krl", $"function main() set_text_speed(0); d(nil, 'before shader'); apply_shader('{shader}'); d(nil, 'after shader') end");
        var project = await fixture.LoadAsync();
        project.Engine.Game.MainMenu = false;
        project.Engine.Theme.Pattern = true;
        project.Engine.Theme.PatternStyle = "waves";
        fixture.Write("engine/theme.json", JsonSerializer.Serialize(project.Engine.Theme, EngineSettings.JsonOptions));
        fixture.Write("engine/game.json", JsonSerializer.Serialize(project.Engine.Game, EngineSettings.JsonOptions));
        await WorkspaceTabsTests.Sta(async () =>
        {
            var window = new GameWindow(project) { ShowInTaskbar = false, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            var backdrop = WorkspaceTabsTests.Find<AnimatedBackground>(window, "AnimatedBackdrop");
            var waveLayer = WorkspaceTabsTests.Find<Grid>(window, "ShaderBackgroundLayer");
            var backing = Assert.IsType<Border>(waveLayer.Children[0]);
            var presenter = (SceneShaderPresenter)typeof(GameWindow).GetField("shaders", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            try
            {
                window.Show();
                await Until(() => backdrop.IsAnimating && WorkspaceTabsTests.Find<TextBlock>(window, "DialogueText").Text == "before shader");
                Assert.Null(backdrop.GetValue(GraphicsEnvironment.LayerProperty));
                Assert.Equal(0, GraphicsEnvironment.For(window).PreparationCount);
                Assert.Equal(0, presenter.RenderCount);
                // Reproduce the tiny height difference introduced by a fractional viewport scale.
                backing.Height = waveLayer.ActualHeight - 1e-10;
                window.UpdateLayout();
                Assert.InRange(waveLayer.ActualHeight - backing.ActualHeight, 1e-12, 1e-8);
                await window.ContinueDialogueAsync();
                await Until(() => presenter.RenderCount >= 4);
                Assert.Equal(expectedCaptures, presenter.Captures);
                Assert.Null(backdrop.GetValue(GraphicsEnvironment.LayerProperty));

                backing.Height = waveLayer.ActualHeight - 8;
                presenter.NotifyContentChanged();
                await Until(() => presenter.Captures > expectedCaptures);
            }
            finally { await window.CloseForProjectDeletionAsync(); }
        });
    }

    [GpuTheory]
    [InlineData("opengl")]
    public async Task FractionalShaderDpi_ReusesCaptureUntilRequestedScaleChanges(string api)
    {
        using var fixture = new TempProject();
        const string shader = "game/shaders/capture.kneshader";
        fixture.Write(shader, Negative("scene").Serialize());
        var project = await fixture.LoadAsync();
        project.Engine.Performance.Graphics.Api = api;
        await WorkspaceTabsTests.Sta(async () =>
        {
            double scale = 1.23456789;
            var target = new Border { Background = Brushes.Blue };
            var panel = new Grid { Width = 480, Height = 270, Children = { target } };
            var window = new Window
            {
                Content = panel, Width = 520, Height = 330, ShowInTaskbar = false,
                ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
            };
            Exception? failure = null;
            await using var presenter = new SceneShaderPresenter(project, panel, _ => target, error => failure = error,
                rasterScale: () => scale);
            try
            {
                window.Show();
                await presenter.SetActiveAsync([shader]);
                await Until(() => presenter.RenderCount >= 1 || failure != null);
                Assert.Null(failure);
                presenter.NotifyContentChanged();
                await Until(() => presenter.RenderCount >= 2 || failure != null);
                Assert.Null(failure);
                Assert.Equal(2, presenter.Captures);
                Assert.Equal(1, presenter.CaptureAllocations);

                // A new DPI can require a new capture even when the pixel dimensions round the same way.
                scale = 1.2346;
                await Until(() => presenter.RenderCount >= 3 || failure != null);
                Assert.Null(failure);
                Assert.Equal(2, presenter.CaptureAllocations);
            }
            finally { window.Close(); }
        });
    }

    private static (int Width, int Height) PixelSize(ImageSource source) => source switch
    {
        D3DImage surface => (surface.PixelWidth, surface.PixelHeight),
        BitmapSource bitmap => (bitmap.PixelWidth, bitmap.PixelHeight),
        _ => throw new InvalidOperationException("The shader must produce a bitmap or a D3DImage.")
    };

    private static VisualScript Negative(string target)
    {
        var graph = ShaderGraphCompiler.Create();
        var invert = BlockLibrary.Create(ScriptNodeKind.ShaderInvert);
        invert.Id = "negative";
        graph.Nodes.Add(invert);
        graph.Nodes.Single(node => node.Kind == ScriptNodeKind.ShaderOutput).Shader!.Inputs["Color"] = new(invert.Id);
        graph.Nodes.Single(node => node.Kind == ScriptNodeKind.ShaderTexture).Shader!.Target = target;
        return graph;
    }

    private static async Task Until(Func<bool> condition)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition() && elapsed.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(15);
        Assert.True(condition());
    }
}
