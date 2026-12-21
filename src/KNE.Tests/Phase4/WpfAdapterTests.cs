// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Media;
using KNE.Tests.Compatibility;
using Xunit;
using static KNE.Tests.Compatibility.PlayerTests;
using static KNE.Tests.PluginSdkPresentationTests;

namespace KNE.Tests.Phase4;

public sealed class WpfAdapterTests
{
    [Theory]
    [InlineData(1280, 720)]
    [InlineData(640, 480)]
    public Task ResizeKeepsClientAndHitTarget(int width, int height) => WorkspaceTabsTests.Sta(async () =>
    {
        using var copy = new CompatibilityProject("A");
        var window = CreateWindow(await copy.LoadAsync());
        try
        {
            window.Show();
            await Start(window);
            window.Width = width;
            window.Height = height;
            window.UpdateLayout();
            Invoke(window, "RenderOutput");
            window.UpdateLayout();
            Assert.Equal(width, window.Width);
            Assert.Equal(height, window.Height);
            Assert.Null(window.PresentationMismatch);
            Assert.Equal("first|second", window.DialogueText.Text);
            Assert.True(window.DialoguePanel.IsVisible);

            var stage = window.GameStage;
            var surface = window.SceneViewport;
            var dpi = VisualTreeHelper.GetDpi(surface);
            var area = new GameViewport(surface.ActualWidth, surface.ActualHeight, dpi.DpiScaleX, dpi.DpiScaleY);
            var button = window.PauseButton;
            var center = new Point(button.ActualWidth / 2, button.ActualHeight / 2);
            var dip = button.TranslatePoint(center, surface);
            var actual = button.TranslatePoint(center, stage);
            var logical = area.ToLogical(dip.X, dip.Y);
            Assert.InRange(Math.Abs(logical.X - actual.X) * area.RasterScale, 0, 1);
            Assert.InRange(Math.Abs(logical.Y - actual.Y) * area.RasterScale, 0, 1);
            var hit = window.InputHitTest(button.TranslatePoint(center, window)) as DependencyObject;
            Assert.True(hit == button || hit != null && button.IsAncestorOf(hit));
        }
        finally { await window.CloseForProjectDeletionAsync(); }
    });

    [Theory]
    [InlineData(960, 540, 1, 0, 0)]
    [InlineData(640, 480, 1.5, 0, 60)]
    [InlineData(1600, 720, 1.5, 160, 0)]
    public void LogicalDipAndPixelCoordinates(double width, double height, double dpi, double left, double top)
    {
        var area = new GameViewport(width, height, dpi, dpi);
        Assert.Equal((left * dpi, top * dpi), area.ToPixels(0, 0));
        Assert.Equal((640d, 360d), area.ToLogical(width / 2, height / 2));
        var point = area.ToPixels(123, 487);
        var hit = area.ToLogical(Math.Round(point.X) / dpi, Math.Round(point.Y) / dpi);
        Assert.InRange(Math.Abs(hit.X - 123) * area.RasterScale, 0, .5);
        Assert.InRange(Math.Abs(hit.Y - 487) * area.RasterScale, 0, .5);
        var signal = GameTriggerInput.Hotspot(new(width / 2, height / 2), new(width, height));
        Assert.Equal(640, signal.X);
        Assert.Equal(360, signal.Y);
    }

    [Fact]
    public Task SuppressPartialOutputAndFallBackBeforeApplying() => WorkspaceTabsTests.Sta(async () =>
    {
        using var copy = new CompatibilityProject("A");
        var window = CreateWindow(await copy.LoadAsync());
        try
        {
            var adapter = Field<object>(window, "playerView");
            SetField(adapter, "mode", "compare");
            window.Show();
            await Start(window);
            Assert.Null(window.PresentationMismatch);

            // Simulate an out-of-band reset of the old control cache. The reference
            // plan sees a difference. The portable state still has the same line.
            SetField(window, "renderedStory", StoryFrame.Empty);
            window.DialogueText.Text = "held";
            SetField(window, "pumpingSceneTime", true);
            try
            {
                Invoke(window, "RenderOutput");
                Assert.Equal("held", window.DialogueText.Text);
                Assert.Null(window.PresentationMismatch);
                Invoke(window, "PresentSceneOutput");
                Assert.Equal("first|second", window.DialogueText.Text);
                Assert.NotNull(window.PresentationMismatch);
            }
            finally { SetField(window, "pumpingSceneTime", false); }
            var mismatch = window.PresentationMismatch;
            SetField(window, "renderedStory", StoryFrame.Empty);
            window.DialogueText.Text = "held again";
            Invoke(window, "RenderOutput");
            Assert.Equal("first|second", window.DialogueText.Text);
            Assert.Same(mismatch, window.PresentationMismatch);
        }
        finally { await window.CloseForProjectDeletionAsync(); }
    });

    [Fact]
    public Task PluginProjectReachesDialogueInTheWindow() => WorkspaceTabsTests.Sta(async () =>
    {
        using var copy = new CompatibilityProject("E");
        var window = CreateWindow(await copy.LoadAsync());
        try
        {
            window.Show();
            await Until(() => window.CanContinueDialogue);
            Assert.Equal("player-v1", window.DialogueText.Text);
            Assert.True(window.DialoguePanel.IsVisible);
            Assert.Contains(Field<PluginHost>(window, "playerPlugins").Api.screens, screen => screen.Id == "screen");
            Assert.Null(window.PresentationMismatch);
        }
        finally { await window.CloseForProjectDeletionAsync(); }
    });

    [Fact]
    public async Task IntermediateDebuggerMessageDoesNotPublishAScene()
    {
        using var copy = new CompatibilityProject("A");
        await using var worker = new ProcessGameSession(await copy.LoadAsync(), _ => { });
        await worker.StartAsync();
        var first = worker.ReadView();
        Assert.Equal("first|second", first.Story.Text);
        var reader = new SessionSnapshotReader();
        var original = reader.Publish(first);
        Assert.Same(original, reader.Publish(worker.ReadView()));
        var journal = new DialogueJournalSnapshot(new(1, 10), 1, [new(1, "", "line", false)]);
        var updated = reader.Publish(first with { Journal = journal });
        Assert.Same(original.Story, updated.Story);
        Assert.Equal("line", Assert.Single(updated.DialogueJournal!.Entries).Text);

        // Model the variables callback between two completed commands. The debugger
        // sees this position immediately, but the next paint still belongs to turn one.
        SetField(worker, "snapshot", new SessionSnapshot(first.Window,
            first.Story with { Text = "partial" }, first.Visuals));
        Assert.Equal("partial", worker.Story.Text);
        Assert.Same(first.Story, worker.ReadView().Story);
        await worker.AdvanceAsync();
        Assert.Equal("menu", worker.ReadView().Story.EndAction);
        Assert.Equal("first|second", first.Story.Text);
    }

    [Fact]
    public void TerminalMenuTakesPriorityAndMediaHonorsVersions()
    {
        var presenter = new RuntimePresenter();
        var generation = presenter.BeginSession();
        var scene = SceneSnapshot.Empty with { Music = "a", MusicVersion = 2, Sound = "b", SoundVersion = 1 };
        var snapshot = new RuntimeSnapshot(new("game", 960, 540, "black"), StorySnapshot.Empty, scene);
        PlayerChanges Changes(long version, RuntimeSnapshot next, bool preview = false)
        {
            var result = presenter.Apply(generation, version, next, new("ru", 960, 540))!.Value;
            return PlayerChanges.Calculate(result.State, snapshot.Window, snapshot.Story, scene, preview, false, false);
        }
        Assert.Equal(default, Changes(1, snapshot));
        var next = snapshot with { Visuals = scene with { MusicVersion = 3, SoundVersion = 2, ScreenVersion = 5 } };
        Assert.Equal(new PlayerChanges(false, false, false, false, false, true, true, true), Changes(2, next));
        var channels = next with { Visuals = next.Visuals with { AudioChannels = [new("sfx"), new("music")] } };
        Assert.Equal(new PlayerChanges(false, false, false, false, false, true, false, false), Changes(3, channels));
        var end = next with { Story = new("completed", "", "", []) { EndAction = "menu" } };
        Assert.Equal(new PlayerChanges { Menu = true }, Changes(4, end));
        Assert.False(Changes(5, end, preview: true).Menu);
    }
}
