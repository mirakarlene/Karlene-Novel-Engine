// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using KNE.Tests.Compatibility;
using Xunit;
using static KNE.Tests.Compatibility.PlayerTests;

namespace KNE.Tests.Phase4;

public sealed class PreviewAdapterTests
{
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task DraftSelectionAndReplay(bool sceneTest) => WorkspaceTabsTests.Sta(async () =>
    {
        using var copy = new CompatibilityProject("D");
        var project = await copy.LoadAsync();
        var original = File.ReadAllText(project.MainScenePath);
        var graph = VisualScript.Parse(original.Replace("\"Строка 101\"", "\"Черновик 101\""));
        var selection = new EditorSelection(project.MainScenePath, graph.Compile(editorPreview: !sceneTest),
            1, "line101", false, graph.FunctionName);
        var window = new SceneTestingWindow(project, selection, sceneTest) { ShowInTaskbar = false };
        var surface = window.SceneSurface;
        var player = CreateWindow(project);
        try
        {
            player.Show();
            window.Show();
            await Until(() => player.ChoicePanel.IsVisible && player.ChoicePanel.Children.Count == 2 &&
                surface.ChoicePanel.IsVisible && surface.ChoicePanel.Children.Count == 2 && surface.IsHitTestVisible);
            var choice = Assert.IsType<PresentedState>(surface.Presentation);
            Assert.Equal(new[] { "Начало", "Середина" }, choice.Answers.Select(a => a.Option.Text));
            Assert.Equal(player.DialogueText.Text, surface.DialogueText.Text);
            var option = (Button)surface.ChoicePanel.Children[1];
            var live = (Button)player.ChoicePanel.Children[1];
            Assert.Equal(live.Tag, option.Tag);
            Assert.Equal(2, option.Tag);
            // The player thickens a focused button's border. Compare hit boxes
            // in the same resting state before dispatching the choice.
            player.DialoguePanel.Focus();
            window.NextFrameButton.Focus();
            foreach (var size in new[] { new Size(1280, 720), new Size(640, 480) })
            {
                window.Width = size.Width;
                window.Height = size.Height;
                player.Width = size.Width;
                player.Height = size.Height;
                player.UpdateLayout();
                window.UpdateLayout();
                Assert.Equal(player.GameStage.RenderSize, surface.PreviewStage.RenderSize);
                var game = Target(player, live, player.GameStage);
                var preview = Target(window, option, surface.PreviewStage);
                Assert.InRange(Math.Abs(game.X - preview.X), 0, 1);
                Assert.InRange(Math.Abs(game.Y - preview.Y), 0, 1);
                Assert.Equal(live.RenderSize, option.RenderSize);
                Assert.Same(choice.Snapshot, surface.Presentation!.Snapshot);
                Assert.Equal(choice.Version, surface.Presentation.Version);
                Assert.Equal(surface.ViewportContent.ActualWidth, surface.Presentation.Area.Width);
            }

            Click(option);
            await Until(() => surface.DialogueText.Text == "Черновик 101" && surface.IsHitTestVisible);
            Assert.Equal("line101", surface.Presentation!.Snapshot.Story.Identity?.BlockId);
            Assert.Equal("Черновик 101", surface.Presentation.Snapshot.Story.Text);
            if (sceneTest)
            {
                Click(window.BackFrameButton);
                await Until(() => surface.Presentation?.Answers.Length == 2 && surface.IsHitTestVisible);
                Assert.True(surface.Presentation!.Generation > choice.Generation);
                Click((Button)surface.ChoicePanel.Children[1]);
                await Until(() => surface.Presentation?.Snapshot.Story.Identity?.BlockId == "line101");
                Assert.Equal("Черновик 101", surface.DialogueText.Text);
            }
            else Assert.False(surface.ChoicePanel.IsHitTestVisible);
        }
        finally
        {
            await window.CloseForProjectDeletionAsync();
            await player.CloseForProjectDeletionAsync();
        }
        Assert.Null(surface.Presentation);
        Assert.Equal(original, File.ReadAllText(project.MainScenePath));
    });

    private static Point Target(Window owner, Button button, FrameworkElement stage)
    {
        var center = new Point(button.ActualWidth / 2, button.ActualHeight / 2);
        Assert.True(button.IsEnabled && center.X > 0 && center.Y > 0);
        var hit = owner.InputHitTest(button.TranslatePoint(center, owner)) as DependencyObject;
        Assert.True(hit == button || hit != null && button.IsAncestorOf(hit));
        return button.TranslatePoint(center, stage);
    }

    [Fact]
    public Task ReplacedSelectionCannotPublishAfterWorkerReturns() => WorkspaceTabsTests.Sta(async () =>
    {
        using var copy = new CompatibilityProject("D");
        var project = await copy.LoadAsync();
        var original = File.ReadAllText(project.MainScenePath);
        var graph = VisualScript.Parse(original);
        var target = new EditorSelection(project.MainScenePath, graph.Compile(editorPreview: true),
            1, "line101", false, graph.FunctionName);
        var surface = new ScenePreview();
        try
        {
            surface.Open(project);
            surface.Select(target);
            // Start the seek synchronously on this Dispatcher, then invalidate it
            // before a worker reply can reach the WPF continuation.
            var pending = WorkspaceTabsTests.Invoke(surface, "RunAsync", true, null!, null!);
            Assert.False(pending.IsCompleted);
            surface.Select(null);
            await pending;
            Assert.Null(surface.Presentation);
            Assert.False(surface.StepButton.IsEnabled);
            Assert.Empty(surface.ChoicePanel.Children);

            surface.Select(target);
            await Until(() => surface.Presentation?.Answers.Length == 2);
            Assert.Equal("Маршрут?", surface.DialogueText.Text);
        }
        finally
        {
            surface.Stop();
            await surface.WaitForShaderShutdownAsync();
        }
        Assert.Equal(original, File.ReadAllText(project.MainScenePath));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task SwitchingTabsClosesOnlyThePendingWindow(bool sceneTest) => WorkspaceTabsTests.Sta(async () =>
    {
        using var copy = new CompatibilityProject("D");
        var project = await copy.LoadAsync();
        var original = File.ReadAllBytes(project.MainScenePath);
        var editor = new ScriptEditor();
        await editor.OpenAsync(project.Path, project.MainScenePath);
        editor.SelectGraphBlocks(["line101"]);
        var tabs = new TabControl { Items = { new TabItem(), new TabItem() }, SelectedIndex = 0 };
        var opened = new List<SceneTestingWindow>();
        int frames = 0, scenes = 0, adapters = 0;
        var factories = new EditorPreviewFactory
        {
            CreateFrame = p => { frames++; return new(p, _ => { }); },
            CreateScene = (p, selection) => { scenes++; return new(p, selection); },
            CreateAdapter = () => { adapters++; return new(); }
        };
        var launcher = new EditorPreviewLauncher(tabs, view =>
        {
            var window = Assert.IsType<SceneTestingWindow>(view);
            opened.Add(window);
            window.ShowInTaskbar = false;
            window.Show();
            if (opened.Count == 2)
            {
                // Invalidate while the worker is still seeking. The first window
                // already has an interactive choice, so it must remain independent.
                Assert.False(window.InitializeAsync().IsCompleted);
                tabs.SelectedIndex = 1;
            }
        }, factories);
        try
        {
            await launcher.OpenAsync(project, editor, sceneTest, "dark", () => tabs.SelectedIndex == 0, default);
            var ready = Assert.Single(opened);
            var previous = Assert.IsType<PresentedState>(ready.SceneSurface.Presentation);
            Assert.Equal(2, previous.Answers.Length);
            await launcher.OpenAsync(project, editor, sceneTest, "dark", () => tabs.SelectedIndex == 0, default);
            Assert.Equal(2, opened.Count);
            Assert.Equal(sceneTest ? 0 : 2, frames);
            Assert.Equal(sceneTest ? 2 : 0, scenes);
            Assert.InRange(adapters, 1, 2);
            var cancelled = opened[1];
            Assert.False(cancelled.IsVisible);
            await cancelled.CloseForProjectDeletionAsync();
            Assert.Null(cancelled.SceneSurface.Presentation);
            Assert.Empty(cancelled.SceneSurface.ChoicePanel.Children);
            Assert.True(ready.IsVisible);
            Assert.Same(previous.Snapshot, ready.SceneSurface.Presentation!.Snapshot);
            Click((Button)ready.SceneSurface.ChoicePanel.Children[1]);
            await Until(() => ready.SceneSurface.DialogueText.Text == "Строка 101");
        }
        finally
        {
            foreach (var window in opened) await window.CloseForProjectDeletionAsync();
            editor.Clear();
        }
        Assert.Equal(original, File.ReadAllBytes(project.MainScenePath));
    });

    [Fact]
    public Task SwitchAwayAndBackInvalidatesPendingCapture() => WorkspaceTabsTests.Sta(async () =>
    {
        using var copy = new CompatibilityProject("D");
        var project = await copy.LoadAsync();
        var editor = new ScriptEditor();
        await editor.OpenAsync(project.Path, project.MainScenePath);
        var tabs = new TabControl { Items = { new TabItem(), new TabItem() }, SelectedIndex = 0 };
        var opened = new List<Window>();
        var launcher = new EditorPreviewLauncher(tabs, opened.Add);
        try
        {
            var pending = launcher.OpenAsync(project, editor, false, "dark", () => tabs.SelectedIndex == 0, default);
            tabs.SelectedIndex = 1;
            tabs.SelectedIndex = 0;
            await pending;
            Assert.Empty(opened);
            await launcher.OpenAsync(project, editor, true, "dark", () => true, default);
            Assert.IsType<SceneTestingWindow>(Assert.Single(opened));
        }
        finally
        {
            foreach (var window in opened) window.Close();
            editor.Clear();
        }
    });
}

public sealed class PreviewGpuTests
{
    [GpuTheory]
    [InlineData(true)]
    [InlineData(false)]
    public Task CloseWithActiveShader(bool sceneTest) => WorkspaceTabsTests.Sta(async () =>
    {
        using var copy = new CompatibilityProject("C");
        var project = await copy.LoadAsync();
        var selection = new EditorSelection(project.MainScenePath, File.ReadAllText(project.MainScenePath), 7, null, false, "main");
        var window = new SceneTestingWindow(project, selection, sceneTest) { ShowInTaskbar = false };
        var surface = window.SceneSurface;
        var shaders = typeof(ScenePreview).GetField("shaders", BindingFlags.Instance | BindingFlags.NonPublic)!;
        SceneShaderPresenter presenter;
        try
        {
            window.Show();
            if (sceneTest)
            {
                await Until(() => window.NextFrameButton.IsEnabled && surface.CharacterImage.Source != null);
                window.NextFrameButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            await Until(() => surface.DialogueText.Text == "Инверсия");
            presenter = Assert.IsType<SceneShaderPresenter>(shaders.GetValue(surface));
            await Until(() => presenter.RenderCount > 0);
            Assert.False(presenter.Disabled);
        }
        finally { await window.CloseForProjectDeletionAsync(); }
        Assert.Null(shaders.GetValue(surface));
        Assert.True(surface.WaitForShaderShutdownAsync().IsCompletedSuccessfully);
        Assert.True((bool)typeof(SceneShaderPresenter).GetField("disposed", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(presenter)!);
    });
}
