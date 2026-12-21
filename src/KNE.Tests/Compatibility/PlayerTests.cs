// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;
using static KNE.Tests.WorkspaceTabsTests;

namespace KNE.Tests.Compatibility;

public sealed class PlayerTests
{
    [Fact]
    public Task A_MenuAcceptsFirstClickTwiceAndWorkersExit() => Sta(async () =>
    {
        using var copy = new CompatibilityProject("A");
        var project = await copy.LoadAsync();
        var window = CreateWindow(project);
        var workers = new List<Process>();
        try
        {
            window.Show();
            // Keep the quick check for ordinary CI and use ten returns for the migration baseline.
            int returns = Environment.GetEnvironmentVariable("KNE_PHASE2_MEASURE") == "1" ? 10 : 2;
            for (int pass = 0; pass < returns; pass++)
            {
                await Start(window);
                var session = Assert.IsType<ProcessGameSession>(Field<IGameSession>(window, "runtime"));
                workers.Add(Process.GetProcessById(session.WorkerProcessId!.Value));
                Assert.Equal("first|second", Find<TextBlock>(window, "DialogueText").Text);
                Assert.Empty(session.Visuals.AudioChannels);
                Assert.Empty(Field<HashSet<string>>(window, "activeAudioChannels"));
                await window.ContinueDialogueAsync();
                Assert.True(Find<Border>(window, "MenuOverlay").IsVisible);
                Assert.False(Find<Border>(window, "DialoguePanel").IsVisible);
                Assert.True(Find<Button>(window, "StartButton").IsEnabled);
                Assert.Null(window.PresentationMismatch);
            }
            // The final return prepares another worker even when the player never clicks again.
            await Field<Task>(window, "openingPreparation").WaitAsync(TimeSpan.FromSeconds(20));
            var prepared = Assert.IsType<ProcessGameSession>(window.PreparedSession);
            workers.Add(Process.GetProcessById(prepared.WorkerProcessId!.Value));
        }
        finally
        {
            await window.CloseForProjectDeletionAsync();
            try { await Task.WhenAll(workers.Select(p => p.WaitForExitAsync())).WaitAsync(TimeSpan.FromSeconds(15)); }
            finally { foreach (var process in workers) process.Dispose(); }
        }
    });

    [Fact]
    public async Task C_SceneCommands()
    {
        using var copy = new CompatibilityProject("C");
        var project = await copy.LoadAsync();
        Assert.Equal("fade", project.Engine.Game.StoryStartTransition.Kind);
        await using var player = new ProcessGameSession(project, _ => { });
        await player.StartAsync();
        Assert.Equal(Path.Combine(copy.Root, "game", "bg.png"), player.Visuals.Background);
        Assert.Equal(Path.Combine(copy.Root, "game", "actor.png"), player.Visuals.Character);
        Assert.Equal("right", player.Visuals.Position);
        Assert.Empty(player.Visuals.Shaders);
        Assert.Equal("{b}Первый{/b}\nВторой", player.Story.Text);
        await player.AdvanceAsync();
        Assert.EndsWith("negative.kneshader", Assert.Single(player.Visuals.Shaders));
        Assert.Equal("Инверсия", player.Story.Text);
        await player.AdvanceAsync();
        Assert.Equal("menu", player.Story.EndAction);
        Assert.Empty(player.Visuals.Shaders);
    }

    [GpuTheory]
    [InlineData(1280, 720)]
    [InlineData(960, 540)]
    public Task C_GpuWindow(int width, int height) => Sta(async () =>
    {
        using var copy = new CompatibilityProject("C");
        var window = CreateWindow(await copy.LoadAsync());
        try
        {
            window.Show();
            await Start(window);
            window.Width = width;
            window.Height = height;
            window.UpdateLayout();
            var actor = Find<Image>(window, "CharacterImage");
            var panel = Find<Border>(window, "DialoguePanel");
            var text = Find<TextBlock>(window, "DialogueText");
            Assert.NotNull(actor.Source);
            Assert.Equal(320, actor.Width);
            Assert.Equal(HorizontalAlignment.Right, actor.HorizontalAlignment);
            Assert.Equal(220, panel.Height);
            Assert.Equal(new Thickness(20), panel.Margin);
            Assert.Equal(TextWrapping.Wrap, text.TextWrapping);
            Assert.Equal("Первый\nВторой", text.Text.ReplaceLineEndings("\n"));
            Assert.True(text.ActualHeight > text.FontSize * 2);
            var menu = Find<Button>(window, "PauseButton");
            var center = menu.TranslatePoint(new Point(menu.ActualWidth / 2, menu.ActualHeight / 2), window);
            Assert.True(window.InputHitTest(center) is DependencyObject hit && (hit == menu || menu.IsAncestorOf(hit)));
            var presenter = Field<SceneShaderPresenter>(window, "shaders");
            Assert.Equal(0, presenter.RenderCount);
            var trace = Phase4.FrameCoordinates.Observe(window, width, height);
            var before = Capture(window, $"{width}-dialogue");
            await window.ContinueDialogueAsync();
            await Until(() => presenter.RenderCount > 0);
            Assert.False(presenter.Disabled);
            Assert.Single(presenter.ActiveProgramPaths);
            window.Hide();
            window.Show();
            await Until(() => window.CanContinueDialogue);
            Assert.Equal("Инверсия", text.Text);
            window.UpdateLayout();
            trace.Record("effect", new { text.Text, Paths = presenter.ActiveProgramPaths.Select(Path.GetFileName) }, 2);
            var after = Capture(window, $"{width}-effect");
            // The upper background contains neither text nor sprites. Check actual RGB inversion
            // with a small tolerance for GPU filtering, without comparing machine-specific glyphs.
            for (int i = 0; i < 3; i++)
                Assert.InRange(before[i] + after[i], 249, 261);
            await window.ContinueDialogueAsync();
            // Visibility changes before WPF has replaced the retained visuals and finished
            // the menu fade. Capturing at that point can still include the previous sprite.
            var overlay = Find<Border>(window, "MenuOverlay");
            var start = Find<Button>(window, "StartButton");
            await Field<Task>(window, "openingPreparation").WaitAsync(TimeSpan.FromSeconds(20));
            await Until(() => overlay.IsVisible && overlay.Opacity == 1 && start.IsVisible && start.IsEnabled && start.ActualWidth > 0);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
            window.UpdateLayout();
            Assert.Empty(presenter.ActiveProgramPaths);
            Assert.Null(actor.Source);
            Assert.Null(Find<Image>(window, "BackgroundImage").Source);
            Capture(window, $"{width}-menu");
            trace.Record("menu", new { overlay.IsVisible, start.IsEnabled, Cleared = actor.Source == null }, 3);
            Assert.Null(window.PresentationMismatch);
            trace.Verify();
        }
        finally { await window.CloseForProjectDeletionAsync(); }
    });

    internal static GameWindow CreateWindow(ProjectInfo project) =>
        new(project, new GameSaveStore(project.Path).WithInstantDialogue())
        {
            ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000
        };

    internal static async Task Start(GameWindow window)
    {
        var button = Find<Button>(window, "StartButton");
        await Until(() => button.IsVisible && button.IsEnabled);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => window.CanContinueDialogue);
    }

    internal static T Field<T>(GameWindow window, string name) =>
        (T)typeof(GameWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;

    internal static async Task Until(Func<bool> ready)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!ready()) await Task.Delay(15, timeout.Token);
    }

    private static byte[] Capture(GameWindow window, string name)
    {
        var view = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view);
        byte[] pixel = new byte[4];
        bitmap.CopyPixels(new Int32Rect(bitmap.PixelWidth / 4, bitmap.PixelHeight / 4, 1, 1), pixel, 4, 0);
        if (Environment.GetEnvironmentVariable("KNE_COMPAT_OUTPUT") is not { Length: > 0 } directory) return pixel;
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(directory, name + ".png"));
        png.Save(stream);
        return pixel;
    }
}
