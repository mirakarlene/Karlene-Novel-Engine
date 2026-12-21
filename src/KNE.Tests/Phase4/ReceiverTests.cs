// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.Loader;
using System.Text.Json;
using KNE.Tests.Compatibility;
using Xunit;

namespace KNE.Tests.Phase4;

public sealed class ReceiverTests
{
    private static readonly PresentationArea Area = new("ru", 1280, 720);
    private static readonly RuntimeSnapshot Sample = new(new("Test", 1280, 720, "black"),
        new("choice", "", "?", ["", "B"]) { PresentationId = 1, ChoiceOptions = [new("", false), new("B", true)] },
        SceneSnapshot.Empty);

    [Fact]
    public void SameStoryCanChangeEveryOtherComponent()
    {
        var target = new RuntimePresenter();
        long session = target.BeginSession();
        long version = 0;
        var snapshot = Sample;
        PresentedState Publish(RuntimeSnapshot next)
        {
            snapshot = next;
            var update = target.Apply(session, ++version, next, Area)!.Value;
            Assert.Same(next, update.State.Snapshot);
            return update.State;
        }

        var first = Publish(snapshot);
        Assert.True(first.ShowDialogue);
        Assert.Null(first.Answers[0].Select());
        Assert.Equal(2, first.Answers[1].Select()!.Option);
        var timed = Publish(snapshot with { Story = snapshot.Story with { ChoiceTimer = new(2, .25, "bar") } });
        Assert.True(first.Answers == timed.Answers);
        Assert.Null(first.Snapshot.Story.ChoiceTimer);
        var scene = Publish(snapshot with { Visuals = snapshot.Visuals with { Background = "lake" } });
        Assert.Same(timed.Snapshot.Story, scene.Snapshot.Story);
        var log = Publish(snapshot with { DialogueJournal = new(new(1, 10), 1, [new(1, "", "line", false)]) });
        Assert.Same(scene.Snapshot.Visuals, log.Snapshot.Visuals);
        var screens = Publish(snapshot with { PluginScreens = ["overlay"] });
        var variables = Publish(snapshot with { Variables = JsonSerializer.SerializeToElement(new { nested = new[] { 1 } }) });
        var window = Publish(snapshot with { Window = snapshot.Window with { Width = 960 } });
        Assert.Same(log.Snapshot.DialogueJournal, window.Snapshot.DialogueJournal);
        Assert.True(screens.Snapshot.PluginScreens == window.Snapshot.PluginScreens);
        Assert.Equal(variables.Snapshot.Variables, window.Snapshot.Variables);
        Assert.Equal(1280, first.Snapshot.Window.Width);
        Assert.Null(target.Apply(session, 1, first.Snapshot, Area));
        Assert.Same(window, target.Current);
        Assert.Throws<ArgumentException>(() => target.Apply(session, version, first.Snapshot, Area));
        var replacement = target.Apply(target.BeginSession(), 1, Sample, Area)!.Value;
        Assert.NotSame(first.Answers[0], replacement.State.Answers[0]);
        Assert.Equal(PresentationEffects.Clear, replacement.Effects);
    }

    [Fact]
    public void RepaintAndEnvironmentDoNotRepeatEffects()
    {
        var target = new RuntimePresenter();
        long session = target.BeginSession();
        var story = new StorySnapshot("input", "", "?", []) { Input = new(), Triggers = [new()], PresentationId = 1 };
        var scene = SceneSnapshot.Empty with { OverlayScreen = "menu", AudioChannels = [new("music", "a")] };
        var snapshot = Sample with { Story = story, Visuals = scene };
        var first = target.Apply(session, 1, snapshot, Area)!.Value;
        Assert.Equal(PresentationEffects.Clear | PresentationEffects.FocusInput | PresentationEffects.SyncScreen |
            PresentationEffects.SyncAudio, first.Effects);
        var repeat = target.Apply(session, 1, snapshot, Area)!.Value;
        Assert.Same(first.State, repeat.State);
        Assert.Equal(PresentationEffects.None, repeat.Effects);
        var language = target.Apply(session, 1, snapshot, Area with { Language = "en" })!.Value;
        Assert.Equal("en", language.State.Area.Language);
        Assert.Equal(PresentationEffects.None, language.Effects);
        var size = target.Apply(session, 1, snapshot, new("en", 960, 540, 1.5))!.Value;
        Assert.Equal(960, size.State.Area.Width);
        Assert.Equal(PresentationEffects.None, size.Effects);
        Assert.Same(snapshot, size.State.Snapshot);
        Assert.Equal("draft", size.State.Frame(TimeSpan.Zero, "draft").Draft);
        Assert.Empty(size.State.Frame(TimeSpan.Zero).Draft);

        PresentationEffects Next(long version, SceneSnapshot visuals) =>
            target.Apply(session, version, snapshot with { Visuals = visuals }, Area)!.Value.Effects;
        Assert.Equal(PresentationEffects.None, Next(2, scene with { AudioChannels = [new("music", "a")] }));
        scene = scene with { ScreenVersion = 2 };
        Assert.Equal(PresentationEffects.SyncScreen, Next(3, scene));
        Assert.Equal(PresentationEffects.SyncAudio, Next(4, scene with { AudioChannels = [new("music", "a", Version: 2)] }));
        var changed = snapshot with { Story = story with { Input = new() { Prompt = "Name" } } };
        Assert.True(target.Apply(session, 5, changed, Area)!.Value.Effects.HasFlag(PresentationEffects.FocusInput));
        Assert.Equal(PresentationEffects.Clear, target.Apply(target.BeginSession(), 1, snapshot with
        {
            Story = story with { Input = new() { AutoFocus = false } }, Visuals = SceneSnapshot.Empty
        }, Area)!.Value.Effects);
    }

    [Fact]
    public void LocalTimeDoesNotAdvanceTheGame()
    {
        var target = new RuntimePresenter();
        var snapshot = Sample with { Story = new("dialogue", "", "text", [])
            { VisiblePrefix = 0, Reveal = new(0, 4, 2, false), RemainingSeconds = 2 } };
        var state = target.Apply(target.BeginSession(), 1, snapshot, Area)!.Value.State;
        Assert.Equal(2, state.Frame(TimeSpan.FromSeconds(1)).VisibleCharacters);
        Assert.Equal(4, state.Frame(TimeSpan.FromSeconds(3)).VisibleCharacters);
        Assert.Equal(0, state.Frame(TimeSpan.Zero, inTransition: true).VisibleCharacters);
        Assert.Equal(2, snapshot.Story.RemainingSeconds);
        Assert.Same(state, target.Current);
    }

    [Fact]
    public async Task OriginalBinaryCanPublishThroughAdapter()
    {
        var loader = new AssemblyLoadContext("presentation-057262c", isCollectible: true);
        try
        {
            var binary = PluginTests.LoadLegacyPlugin(loader, "KNE", "SessionSnapshotContract");
            var legacy = (IGameSession)Activator.CreateInstance(binary.GetType("LegacySnapshot", true)!)!;
            await using var receiver = new PresentationReceiver(legacy.AsRuntimeSession(), new());
            var result = (await receiver.Execute(new SessionCommand.Start()))!.Value;
            Assert.Equal("legacy", result.State.Snapshot.Window.Title);
            Assert.Empty(result.State.Snapshot.PluginScreens);
        }
        finally { loader.Unload(); }
    }

    [Fact]
    public async Task WorkerPreservesEmptyAnswerThroughInputAndDisposal()
    {
        using var copy = new CompatibilityProject("B");
        var project = await copy.LoadAsync();
        var seed = SessionProjection.ToPortable(await Phase3.SessionTests.Initial(project));
        var target = new RuntimePresenter();
        PresentedState first;
        await using (var receiver = new PresentationReceiver(new ProcessGameSession(project, _ => { }).AsRuntimeSession(), target))
        {
            first = (await receiver.Restore(seed))!.Value.State;
            var input = (await receiver.Execute(first.Answers[0].Select()!))!.Value;
            Assert.True(input.State.ShowInput);
            Assert.True(input.Effects.HasFlag(PresentationEffects.FocusInput));
            var reply = (await receiver.Execute(new SessionCommand.Submit("Мира")))!.Value.State;
            var expected = ShellTrace.Reference("B").Single(row => row!["Action"]!.ToString() == "input")!;
            Assert.Equal(expected["Observed"]!["Applied"]!.ToString(), reply.Snapshot.Story.Text);
        }
        Assert.Equal("", first.Answers[0].Option.Text);
        Assert.Equal(842, first.Snapshot.Variables.GetProperty("Globals").GetProperty("state").GetProperty("roll").GetInt32());
    }

    [Fact]
    public async Task LateResponseAfterReplacementCannotOverwriteCurrentFrame()
    {
        var target = new RuntimePresenter();
        var source = new DelayedSession();
        await using var receiver = new PresentationReceiver(source, target);
        var pending = receiver.Execute(new SessionCommand.Trigger("click"));
        Assert.Equal(0, source.Reads);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            receiver.Execute(new SessionCommand.Start(), new CancellationToken(canceled: true)));
        var queued = receiver.Execute(new SessionCommand.Advance());
        Assert.Equal(1, source.Commands);
        long replacement = target.BeginSession();
        var current = target.Apply(replacement, 1, Sample, Area)!.Value.State;
        source.Release.SetResult();
        Assert.Null(await pending);
        Assert.Null(await queued);
        Assert.Equal(2, source.Reads);
        Assert.Equal(2, source.Commands);
        Assert.Same(current, target.Current);
    }

    private sealed class DelayedSession : IRuntimeSession
    {
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Commands, Reads;
        public RuntimeSnapshot Snapshot { get { Reads++; return Sample; } }
        public Task ExecuteAsync(SessionCommand command, CancellationToken token)
        {
            Commands++;
            return Release.Task;
        }
        public Task<SessionCheckpoint> GetCheckpointAsync(CancellationToken token) => throw new NotSupportedException();
        public Task RestoreAsync(SessionCheckpoint checkpoint, CancellationToken token) => throw new NotSupportedException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
