// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using KNE;

using KNE.Graphics.Abstractions;
using KNE.Rendering;
using Xunit;

namespace Kne.GraphicsPrototype.Tests;

public class LifecycleTests
{
    private static readonly PresentationArea Area = new("ru", 1280, 720);
    private static readonly GameViewport Full = new(1280, 720, 1, 1);
    private static readonly SceneTheme Theme = new();
    private static readonly SceneResources Empty = SceneResources.Empty;
    private static readonly RuntimeSnapshot Sample = new(new("local", 1280, 720, "#123456"),
        new("dialogue", "Мира", "Реплика", []), SceneSnapshot.Empty);

    private sealed class LocalSource : IRuntimeSession
    {
        public int Reads, Starts;
        public RuntimeSnapshot Snapshot { get { Reads++; return Sample; } }
        public Task ExecuteAsync(SessionCommand command, CancellationToken token)
        {
            Assert.IsType<SessionCommand.Start>(command);
            Starts++;
            return Task.CompletedTask;
        }
        public Task RestoreAsync(SessionCheckpoint checkpoint, CancellationToken token) => throw new NotSupportedException();
        public Task<SessionCheckpoint> GetCheckpointAsync(CancellationToken token) => throw new NotSupportedException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static DrawingFrame Prepare(SceneSurface surface) =>
        surface.Prepare(Full, TimeSpan.Zero, Theme, Empty)!;

    [Fact]
    public void DrawingAssemblyNeedsOnlySystemTypes()
    {
        Assert.All(typeof(DrawingFrame).Assembly.GetReferencedAssemblies(), a => Assert.StartsWith("System.", a.Name));
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name is
            "PresentationCore" or "PresentationFramework" or "KNE" or "Game" or "NLua" or "Veldrid" or "SkiaSharp");
        if (Environment.GetEnvironmentVariable("KNE_PROTOTYPE_CORE_ONLY") is { Length: > 0 } root)
        {
            // Verify where the test host actually loaded CoreCLR. Checking
            // just the CLI used to start VSTest could miss a host fallback.
            string shared = Path.Combine(Path.GetFullPath(root), "shared");
            Assert.Equal("Microsoft.NETCore.App", Path.GetFileName(Assert.Single(Directory.GetDirectories(shared))));
            Assert.StartsWith(shared + Path.DirectorySeparatorChar, typeof(object).Assembly.Location,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ResourceRevisionAndViewportAreIndependentOfTheGameTurn()
    {
        var session = new SceneSession();
        var id = session.BeginSession();
        var state = Sample with { Visuals = SceneSnapshot.Empty with { Character = "actor" } };
        await session.ConfirmAsync(id, 1, Area, _ => Task.FromResult(state));
        var target = new Recorder();
        using var surface = new SceneSurface(session, target);
        Assert.Throws<NotSupportedException>(() => Prepare(surface));
        var res = Empty with { Images = Empty.Images.Add("actor", new("asset-1", 10, 10)) };
        var first = surface.Prepare(Full, TimeSpan.Zero, Theme, res)!;
        var second = surface.Prepare(Full, TimeSpan.Zero, Theme, res with { Revision = 42 })!;
        Assert.Equal(0, Assert.IsType<Image>(first.Commands[1].Paint).Texture.Revision);
        Assert.Equal(42, Assert.IsType<Image>(second.Commands[1].Paint).Texture.Revision);
        Assert.False(surface.TryPresent(first));
        Assert.True(surface.TryPresent(second));
        Assert.Equal(first.Id.Publication, second.Id.Publication);
        Assert.Equal(first.Id.Surface, second.Id.Surface);
        Assert.NotEqual(first.Id.Frame, second.Id.Frame);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            surface.Prepare(Full with { DpiX = double.NaN }, TimeSpan.Zero, Theme, res));
        Assert.Single(target.Frames);
    }

    [Fact]
    public async Task LocalSourceAndTwoWindowsShareOneConfirmation()
    {
        await using var local = new LocalSource();
        var session = new SceneSession();
        long generation = session.BeginSession();
        var command = new SessionCommand.Start();
        var update = await session.ExecuteAsync(generation, 1, Area, local, command);
        Assert.Equal(PresentationEffects.Clear, update!.Value.Effects);
        var recorder = new Recorder();
        using var a = new SceneSurface(session, recorder);
        using var b = new SceneSurface(session, recorder);
        var stale = Prepare(a);
        var first = Prepare(a);
        var second = b.Prepare(new(960, 540, 2, 1.5), TimeSpan.Zero, Theme, Empty)!;
        Assert.False(a.TryPresent(stale));
        Assert.False(b.TryPresent(first));
        Assert.True(a.TryPresent(first));
        Assert.False(a.TryPresent(first));
        Assert.NotEqual(first.Id.Surface, second.Id.Surface);
        Assert.True(stale.Commands == first.Commands);
        Assert.Equal(first.Commands.ToArray(), second.Commands.ToArray());
        Assert.Equal(new Projection(0, 0, 1.5, 1.125), second.Projection);
        a.Dispose();
        Assert.Throws<ObjectDisposedException>(() => Prepare(a));
        Assert.True(b.TryPresent(second));
        var resized = b.Prepare(new(1000, 720, 1.5, 1.5), TimeSpan.Zero, Theme, Empty)!;
        Assert.True(resized.Projection.Top > 0);
        Assert.True(resized.Commands == second.Commands);
        Assert.Null(b.Prepare(new(0, 0, 1, 1), TimeSpan.Zero, Theme, Empty));
        Assert.False(b.TryPresent(resized));
        var duplicate = await session.ExecuteAsync(generation, 1, Area, local, command);
        Assert.Equal(PresentationEffects.None, duplicate!.Value.Effects);
        Assert.Same(update.Value.State, session.Current);
        Assert.Equal((1, 1), (local.Starts, local.Reads));
        Assert.Equal(2, recorder.Frames.Count);
    }

    [Fact]
    public async Task LateResponseQueuedCommandAndOldFrameCannotCrossGenerations()
    {
        var session = new SceneSession();
        long old = session.BeginSession();
        await session.ConfirmAsync(old, 1, Area, _ => Task.FromResult(Sample));
        var target = new Recorder();
        using var window = new SceneSurface(session, target);
        var oldFrame = Prepare(window);
        var reply = new TaskCompletionSource<RuntimeSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayed = session.ConfirmAsync(old, 2, Area, _ => reply.Task);
        var queued = session.ConfirmAsync(old, 3, Area, _ => throw new InvalidOperationException("stale command ran"));
        Assert.False(queued.IsCompleted);
        long current = session.BeginSession();
        Assert.Null(window.Content);
        Assert.Null(window.Prepare(Full, TimeSpan.Zero, Theme, Empty));
        var next = await session.ConfirmAsync(current, 1, Area, _ => Task.FromResult(Sample with
        {
            Story = Sample.Story with { Text = "new" }
        })).WaitAsync(TimeSpan.FromSeconds(5));
        reply.SetResult(Sample);
        Assert.Null(await delayed);
        Assert.Null(await queued);
        Assert.Same(next!.Value.State, session.Current);
        Assert.False(window.TryPresent(oldFrame));
        var frame = Prepare(window);
        await session.ConfirmAsync(current, 2, Area, _ => Task.FromResult(Sample));
        Assert.False(window.TryPresent(frame));
        Assert.Null(await session.ConfirmAsync(current, 1, Area, _ => throw new InvalidOperationException()));
        Assert.True(window.TryPresent(Prepare(window)));
        Assert.Equal(current, Assert.Single(target.Frames).Id.Session);
    }

    [Fact]
    public async Task PreflightRejectsLastScreenBeforeDeliveryAndReplacementHasNoEffects()
    {
        var session = new SceneSession();
        long id = session.BeginSession();
        var input = Sample with
        {
            Story = new("input", "", "?", []) { Input = new() { IsPassword = true } },
            Visuals = SceneSnapshot.Empty with { OverlayScreen = "main", ScreenLayer = "main",
                AudioChannels = [new("music", "song")] },
            PluginScreens = ["one", "two"]
        };
        var first = await session.ConfirmAsync(id, 1, Area, _ => Task.FromResult(input));
        Assert.Equal(PresentationEffects.Clear | PresentationEffects.FocusInput | PresentationEffects.SyncScreen |
            PresentationEffects.SyncAudio, first!.Value.Effects);
        var target = new Recorder();
        using var old = new SceneSurface(session, target);
        ImmutableArray<Draw> Mark(uint color) => [new(new(0, 0, 1, 1), new(0, 0, 1, 1), new Rectangle(color))];
        var screens = Empty.Screens.Add("main", Mark(1)).Add("one", Mark(2));
        var partial = Empty with { Screens = screens };
        var error = Assert.Throws<NotSupportedException>(() => old.Prepare(Full, TimeSpan.Zero, Theme, partial));
        Assert.Contains("two", error.Message);
        Assert.Null(old.Content);
        Assert.Empty(target.Frames);
        using var replacement = new SceneSurface(session, target);
        var resources = partial with { Screens = screens.Add("two", Mark(3)) };
        var retry = await session.ConfirmAsync(id, 1, Area, _ => throw new InvalidOperationException());
        Assert.Equal(PresentationEffects.None, retry!.Value.Effects);
        var frame = replacement.Prepare(Full, TimeSpan.Zero, Theme, resources, "аб")!;
        Assert.True(replacement.TryPresent(frame));
        Assert.Equal(["main", "one", "two"], replacement.Content!.Screens.ToArray());
        Assert.Equal(new Rectangle(1), frame.Commands[1].Paint);
        Assert.Equal(new Rectangle(2), frame.Commands[^2].Paint);
        Assert.Equal(new Rectangle(3), frame.Commands[^1].Paint);
        Assert.Contains(frame.Commands, c => c.Paint is Text { Value: "●●" });
        Assert.DoesNotContain(frame.Commands, c => c.Paint is Text { Value: "аб" });
        Assert.Same(input, session.Current!.Snapshot);

        var overlay = input with { Visuals = input.Visuals with { ScreenLayer = "overlay" } };
        await session.ConfirmAsync(id, 2, Area, _ => Task.FromResult(overlay));
        var after = replacement.Prepare(Full, TimeSpan.Zero, Theme, resources)!;
        Assert.Equal(new Rectangle(1), after.Commands[^3].Paint);
        Assert.Equal(new Rectangle(2), after.Commands[^2].Paint);
        Assert.Equal(new Rectangle(3), after.Commands[^1].Paint);
        Assert.Throws<NotSupportedException>(() => replacement.Prepare(Full, TimeSpan.Zero, Theme, partial));
        Assert.False(replacement.TryPresent(after));
        Assert.Single(target.Frames);
    }

    [Fact]
    public async Task WaveReusesPlanAndPreservesEarlierFrameTime()
    {
        var session = new SceneSession();
        var story = Sample.Story with { TextEffect = new() { Kind = "wave", Speed = 2 } };
        await session.ConfirmAsync(session.BeginSession(), 1, Area, _ => Task.FromResult(Sample with { Story = story }));
        using var surface = new SceneSurface(session, new Recorder());
        var first = Prepare(surface);
        Assert.True(surface.TryPresent(first));
        var body = Assert.IsType<Text>(first.Commands.Last().Paint);
        Assert.True(body.UseFrameTime);
        Assert.Equal("wave", body.Motion!.Kind);
        var second = surface.Prepare(Full, TimeSpan.FromMilliseconds(125), Theme, Empty)!;
        Assert.Same(first.Plan, second.Plan);
        Assert.Same(body, second.Commands.Last().Paint);
        Assert.Equal(TimeSpan.Zero, first.Time);
        Assert.Equal(TimeSpan.FromMilliseconds(125), second.Time);
        Assert.True(surface.TryPresent(second));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RevealUsesWholeUnicodeElementsAndDoesNotMutateTheSource(bool suffix)
    {
        var session = new SceneSession();
        var story = Sample.Story with
        {
            Text = "{b}а\u0301{/b}😀Б", VisibleSuffix = suffix ? 1 : null, VisiblePrefix = suffix ? null : 1,
            RemainingSeconds = 2, Reveal = new(1, 3, 2, suffix)
        };
        await session.ConfirmAsync(session.BeginSession(), 1, Area, _ => Task.FromResult(Sample with { Story = story }));
        using var surface = new SceneSurface(session, new Recorder());
        var first = Assert.IsType<Text>(Prepare(surface).Commands.Last().Paint);
        var next = surface.Prepare(Full, TimeSpan.FromSeconds(1), Theme, Empty)!;
        var text = Assert.IsType<Text>(next.Commands.Last().Paint);
        Assert.Equal(suffix ? "Б" : "а\u0301", first.Value.Substring(first.Start, first.Length));
        Assert.Equal(suffix ? "😀Б" : "а\u0301😀", text.Value.Substring(text.Start, text.Length));
        Assert.Equal(first.Value, text.Value);
        Assert.Same(story, session.Current!.Snapshot.Story);
    }

    [Fact]
    public async Task LockedAndEmptyAnswersKeepTheirOriginalIndices()
    {
        var story = new StorySnapshot("choice", "", "?", ["", "B", "C"])
        {
            ChoiceOptions = [new("", false), new("B", true), new("C", false)],
            ChoicePlacement = ChoicePlacement.AboveCenter, ChoiceTextAlignment = ChoiceTextAlignment.Right
        };
        var session = new SceneSession();
        await session.ConfirmAsync(session.BeginSession(), 1, Area, _ => Task.FromResult(Sample with { Story = story }));
        using var surface = new SceneSurface(session, new Recorder());
        var frame = Prepare(surface);
        var rows = surface.Content!.Answers;
        Assert.Equal([1, 2, 3], rows.Select(r => r.Index).ToArray());
        Assert.Null(session.Current!.Answers[0].Select());
        Assert.Equal(2, session.Current.Answers[1].Select()!.Option);
        Assert.False(rows[2].Option.IsEnabled);
        Assert.Contains(frame.Commands, c => c.Bounds == rows[0].Bounds && c.Paint is Text { Value: "", Alignment: Alignment.Right });
    }

    [Fact]
    public async Task FailedAndCancelledOperationsDoNotCommit()
    {
        var session = new SceneSession();
        long id = session.BeginSession();
        await Assert.ThrowsAsync<IOException>(() => session.ConfirmAsync(id, 1, Area, _ => throw new IOException()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            session.ConfirmAsync(id, 1, Area, _ => Task.FromResult(Sample), new CancellationToken(true)));
        Assert.Null(session.Current);
        Assert.NotNull(await session.ConfirmAsync(id, 1, Area, _ => Task.FromResult(Sample)));
    }
}
