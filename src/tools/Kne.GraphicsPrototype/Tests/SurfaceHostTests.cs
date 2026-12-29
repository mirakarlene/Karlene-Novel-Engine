// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using KNE.Player.UI;
using KNE.Graphics.Abstractions;
using KNE.Rendering;
using Xunit;

namespace Kne.GraphicsPrototype.Tests;

public sealed class SurfaceHostTests
{
    private static readonly GameViewport Full = new(1280, 720, 1, 1);
    private static readonly PresentationArea Area = new("ru", 1280, 720);
    private static readonly SceneTheme Theme = new();
    private static readonly SceneResources Empty = SceneResources.Empty;
    private static readonly RuntimeSnapshot Input = new(new("local", 1280, 720, "#123456"),
        new("input", "", "?", []) { Input = new() }, SceneSnapshot.Empty);

    private sealed class Target(OutputMode api) : IFrameOutput
    {
        public OutputMode Api => api;
        public GameViewport View { get; private set; } = Full;
        public bool RefreshPending { get; set; }
        public Action? OnVerify, OnDraw, OnRebuild;
        public int Closed, Resizes;
        public readonly List<DrawingFrame> Frames = [];
        public void Verify(CancellationToken token) => OnVerify?.Invoke();
        public void Rebuild(GameViewport view, OutputLoss loss)
        {
            OnRebuild?.Invoke();
            Resizes++;
            View = view;
            RefreshPending = false;
        }
        public void Present(DrawingFrame frame)
        {
            Assert.Equal(0, Closed);
            OnDraw?.Invoke();
            Frames.Add(frame);
        }
        public void Dispose() => Closed++;
    }

    private static PluginDescriptor Plugin(PluginRequirements requirements) =>
        new("example", 1, PluginRole.Player, System.Collections.Immutable.ImmutableDictionary<string, int>.Empty, requirements, true);

    [Fact]
    public async Task RestartDropsDraftAndPreparedFrameWithoutReopeningDevice()
    {
        var stream = new SceneSession();
        var output = new Target(OutputMode.Vulkan);
        int opens = 0;
        using var host = new SurfaceHost(stream, OutputMode.Auto, (_, _) => { opens++; return output; });
        host.Open([]);
        long first = host.BeginSession();
        await stream.ConfirmAsync(first, 1, Area, _ => Task.FromResult(Input));
        host.Elapsed = TimeSpan.FromSeconds(2);
        host.Draft = "old";
        var stale = host.Surface!;
        var queued = stale.Prepare(Full, host.Elapsed, Theme, Empty, host.Draft)!;

        long second = host.BeginSession();
        Assert.True(second > first);
        Assert.Null(stream.Current);
        Assert.Equal("", host.Draft);
        Assert.Equal(TimeSpan.Zero, host.Elapsed);
        Assert.False(stale.TryPresent(queued));
        await stream.ConfirmAsync(second, 1, Area, _ => Task.FromResult(Input));
        host.Paint(Theme, Empty);
        Assert.Equal(second, Assert.Single(output.Frames).Id.Session);
        Assert.Equal(1, opens);
        Assert.Equal(0, output.Closed);
    }

    [Fact]
    public async Task PlaybackRestoresDraftAndResumesAtFrozenTimeAfterMinimize()
    {
        var stream = new SceneSession();
        var clients = new List<Target>();
        using var host = new SurfaceHost(stream,OutputMode.Auto,(api,_) =>
        {
            var next = new Target(api);
            clients.Add(next);
            return next;
        });
        host.Open([]);
        long id = host.BeginPlayback();
        int reads = 0;
        await stream.ConfirmAsync(id,1,Area,_=>{reads++; return Task.FromResult(Input);});
        host.Draft = "unsent";
        Assert.True(host.Paint(Theme,Empty));
        Assert.False(host.Paint(Theme,Empty));
        host.Elapsed = TimeSpan.FromMilliseconds(125);
        Assert.False(host.Resize(1,default,Theme,Empty));
        host.Elapsed = TimeSpan.FromSeconds(15);
        clients[0].OnDraw = ()=>throw new OutputFault("borrow","lost");
        Assert.True(host.Resize(2,Full,Theme,Empty));
        var restored = Assert.Single(clients[1].Frames);
        Assert.Equal(TimeSpan.FromMilliseconds(125),restored.Time);
        Assert.Contains(restored.Commands,c=>c.Paint is Text { Value: "unsent" });
        Assert.True(host.Replace(Theme,Empty));
        Assert.True(host.Paint(Theme,Empty));
        Assert.Single(clients[2].Frames);
        Assert.Equal(1,reads);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClosingAPlaybackRejectsLateDataWithoutInvalidatingOtherOwners(bool replace)
    {
        var stream = new SceneSession();
        var output = new Target(OutputMode.Vulkan);
        using var host = new SurfaceHost(stream,OutputMode.Auto,(_,_)=>output);
        host.Open([]);
        var id = host.BeginPlayback();
        var response = new TaskCompletionSource<RuntimeSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = stream.ConfirmAsync(id,1,Area,_=>response.Task,host.Closing);
        if (replace) await stream.ConfirmAsync(stream.BeginSession(),1,Area,_=>Task.FromResult(Input));
        host.RequestClose();
        host.Dispose();
        response.SetResult(Input);
        Assert.Null(await pending);
        Assert.Equal(replace,stream.Current!=null);
        Assert.Empty(output.Frames);
        Assert.Equal(1,output.Closed);
    }

    [Fact]
    public void PluginPolicyRunsBeforeFactory()
    {
        var count = 0;
        using var host = new SurfaceHost(new(), OutputMode.Auto, (api, _) => { count++; return new Target(api); });
        Assert.Throws<NotSupportedException>(() => host.Open(null));
        Assert.Throws<NotSupportedException>(() => host.Open([Plugin(PluginRequirements.Unknown)]));
        Assert.Throws<NotSupportedException>(() => host.Open([Plugin(PluginRequirements.Wpf)]));
        var portable = Plugin(PluginRequirements.Portable);
        Assert.Throws<NotSupportedException>(() => host.Open([portable with { SchemaVersion = 2 }]));
        Assert.Throws<NotSupportedException>(() => host.Open([portable with { Contributions = portable.Contributions.Add("screens", 1) }]));
        Assert.Equal(0, count);
        host.Open([portable]);
        Assert.Equal(OutputMode.Vulkan, host.Active!.Api);
        Assert.Equal(1, count);
    }

    [Theory]
    [InlineData(OutputMode.Vulkan, 1)]
    [InlineData(OutputMode.OpenGL, 1)]
    [InlineData(OutputMode.Auto, 2)]
    public void FailedAttemptsAreOrderedAndReleased(OutputMode mode, int count)
    {
        List<Target> targets = [];
        using var host = new SurfaceHost(new(), mode, (api, _) =>
        {
            Assert.All(targets, t => Assert.Equal(1, t.Closed));
            var target = new Target(api) { OnVerify = () => throw new OutputFault("control", "failed") };
            targets.Add(target);
            return target;
        });
        var error = Assert.Throws<OutputUnavailable>(() => host.Open([]));
        Assert.Equal(count, targets.Count);
        Assert.Equal(count, error.Attempts.Count(a => a.Error != null));
        Assert.All(targets, t => Assert.Equal(1, t.Closed));
        Assert.Null(host.Active);
    }

    [Fact]
    public void CancellationDuringPreparationCannotRetry()
    {
        SurfaceHost? owner = null;
        var target = new Target(OutputMode.Vulkan) { OnVerify = () => owner!.RequestClose() };
        using var host = owner = new SurfaceHost(new(), OutputMode.Auto, (_, _) => target);
        Assert.Throws<OperationCanceledException>(() => host.Open([]));
        Assert.Single(host.Attempts);
        Assert.Equal(1, target.Closed);
        Assert.Null(host.Active);
        host.Dispose();
        host.Dispose();
    }

    [Fact]
    public async Task ScreenOrProjectFailureLeavesHealthyTargetAndNoFallback()
    {
        var session = new SceneSession();
        var id = session.BeginSession();
        await session.ConfirmAsync(id, 1, Area, _ => Task.FromResult(Input with { PluginScreens = ["first", "last"] }));
        var valid = Empty with { Screens = Empty.Screens.Add("first", []).Add("last", []) };
        var first = new Target(OutputMode.Vulkan);
        var candidate = new Target(OutputMode.Vulkan);
        int calls = 0;
        using var host = new SurfaceHost(session, OutputMode.Auto, (_, _) => ++calls == 1 ? first : candidate);
        host.Open([]);
        host.Paint(Theme, valid);
        Assert.Throws<NotSupportedException>(() => host.Replace(Theme, valid with { Screens = valid.Screens.Remove("last") }));
        Assert.Same(first, host.Active);
        Assert.Equal(1, candidate.Closed);
        host.Paint(Theme, valid);
        Assert.Equal(2, first.Frames.Count);
        first.OnDraw = () => throw new InvalidDataException("plugin failure");
        Assert.Throws<InvalidDataException>(() => host.Paint(Theme, valid));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task ConfirmationDuringReplacementKeepsDraftAndDoesNotRepeatEffects()
    {
        var session = new SceneSession();
        long generation = session.BeginSession();
        int reads = 0;
        var first = new Target(OutputMode.Vulkan);
        var replacement = new Target(OutputMode.Vulkan);
        int calls = 0;
        using var host = new SurfaceHost(session, OutputMode.Auto, (_, _) => ++calls == 1 ? first : replacement)
            { Draft = "ответ", Elapsed = TimeSpan.FromMilliseconds(125) };
        host.Open([]);
        var initial = await session.ConfirmAsync(generation, 1, Area, _ => { reads++; return Task.FromResult(Input); });
        Assert.True(initial!.Value.Effects.HasFlag(PresentationEffects.FocusInput));
        var stale = host.Surface!;
        var queued = stale.Prepare(Full, TimeSpan.Zero, Theme, Empty)!;
        var pending = new TaskCompletionSource<RuntimeSnapshot>();
        var confirm = session.ConfirmAsync(generation, 2, Area, _ => { reads++; return pending.Task; });
        replacement.OnVerify = () =>
        {
            Assert.Equal(0, first.Closed);
            pending.SetResult(Input with { Story = Input.Story with { Text = "new" } });
        };
        Assert.True(host.Replace(Theme, Empty));
        Assert.NotNull(await confirm);
        Assert.False(stale.TryPresent(queued));
        Assert.True(host.Paint(Theme, Empty));
        var frame = Assert.Single(replacement.Frames);
        Assert.Equal(2, frame.Id.Publication);
        Assert.Contains(frame.Commands, c => c.Paint is Text { Value: "ответ" });
        Assert.Equal(host.Elapsed, frame.Time);
        Assert.Equal(1, first.Closed);
        Assert.Equal(2, reads);
        Assert.NotEqual(queued.Id.Surface, frame.Id.Surface);
    }

    [Fact]
    public async Task DeviceLossDuringResizeKeepsInterruptedTransitionAndNewFrameRate()
    {
        var stream = new SceneSession();
        var outputs = new List<Target>();
        using var host = new SurfaceHost(stream, OutputMode.Auto, (api, _) =>
        {
            var target = new Target(api);
            outputs.Add(target);
            return target;
        });
        host.Open([]);
        long generation = host.BeginPlayback();
        for (int visit = 1; visit <= 2; visit++)
        {
            var scene = new SceneVisit("scene", "main", visit, new()
            {
                InitialState = default, EntryTransition = new("dissolve", 1)
            });
            var snapshot = Input with { Visuals = SceneSnapshot.Empty with { Scene = scene } };
            await stream.ConfirmAsync(generation, visit, Area, _ => Task.FromResult(snapshot));
            Assert.True(host.Paint(Theme, Empty));
        }
        host.Elapsed = TimeSpan.FromMilliseconds(500);
        host.SetFrameRate(30);
        outputs[0].OnRebuild = () => throw new OutputFault("resize-device", "lost");
        Assert.True(host.Resize(1, new(960, 540, 1, 1), Theme, Empty));
        Assert.Equal(2, outputs.Count);
        Assert.Equal(1, outputs[0].Closed);
        Assert.Equal(OutputMode.Vulkan, outputs[1].Api);
        var frame = Assert.Single(outputs[1].Frames);
        Assert.Equal(.5, Assert.IsType<FrameTransition>(frame.Transition).Progress);
        Assert.Equal(TimeSpan.FromTicks(5333334), host.Deadline);
        Assert.Equal(2, stream.Current!.Version);
    }

    [Fact]
    public async Task RecoveryIsBoundedAndClosingDuringRebuildStopsReplay()
    {
        var session = new SceneSession();
        await session.ConfirmAsync(session.BeginSession(), 1, Area, _ => Task.FromResult(Input));
        var first = new Target(OutputMode.Vulkan) { OnDraw = () => throw new OutputFault("present", "lost", OutputLoss.Surface) };
        using var host = new SurfaceHost(session, OutputMode.Auto, (_, _) => first);
        host.Open([]);
        first.OnRebuild = host.RequestClose;
        Assert.Throws<OperationCanceledException>(() => host.Paint(Theme, Empty));
        Assert.Empty(first.Frames);
        Assert.Single(host.Attempts, a => a.Stage == "begin");
    }

    [Theory]
    [InlineData(OutputMode.Vulkan)]
    [InlineData(OutputMode.Auto)]
    public async Task RepeatedDeviceLossHasOneBudgetAcrossRestarts(OutputMode mode)
    {
        var stream = new SceneSession();
        var targets = new List<Target>();
        using var host = new SurfaceHost(stream, mode, (api, _) =>
        {
            var next = new Target(api);
            targets.Add(next);
            return next;
        });
        host.Open([]);
        for (int i = 1; i <= 4; i++)
        {
            var generation = host.BeginSession();
            await stream.ConfirmAsync(generation, 1, Area, _ => Task.FromResult(Input));
            host.Draft = "draft";
            host.Elapsed = TimeSpan.FromSeconds(i);
            var prior = targets.Last();
            Assert.Equal(OutputMode.Vulkan, prior.Api);
            prior.RefreshPending = true;
            Assert.True(host.Paint(Theme, Empty));
            Assert.Equal(1, prior.Resizes);
            prior.OnDraw = () => throw new OutputFault("submit", "lost");
            if (i == 4 && mode == OutputMode.Vulkan)
            {
                Assert.Throws<OutputUnavailable>(() => host.Paint(Theme, Empty));
                Assert.Throws<OutputUnavailable>(() => host.Open([]));
                Assert.Null(host.Active);
                Assert.Equal(4, targets.Count);
            }
            else
            {
                Assert.True(host.Paint(Theme, Empty));
                var current = targets.Last();
                Assert.Equal(i == 4 ? OutputMode.OpenGL : OutputMode.Vulkan, current.Api);
                var frame = Assert.Single(current.Frames);
                Assert.Equal(host.Elapsed, frame.Time);
                Assert.Contains(frame.Commands, c => c.Paint is Text { Value: "draft" });
            }
            Assert.Equal(1, prior.Closed);
            Assert.Equal(generation, stream.Current!.Generation);
        }
        Assert.Single(host.Attempts, a => a.Stage == "recovery-limit");
    }

    [Fact]
    public async Task ReplacementReleasesInputBeforeWindowAndRepeatedGlLossStops()
    {
        var stream = new SceneSession();
        var targets = new List<Target>();
        var retired = new List<Target>();
        using var host = new SurfaceHost(stream, OutputMode.OpenGL, (api, _) =>
        {
            var target = new Target(api);
            targets.Add(target);
            return target;
        });
        host.Retiring += output =>
        {
            var current = Assert.IsType<Target>(output);
            Assert.Same(host.Active, current);
            Assert.Equal(0, current.Closed);
            retired.Add(current);
        };
        host.Open([]);
        var generation = host.BeginSession();
        await stream.ConfirmAsync(generation, 1, Area, _ => Task.FromResult(Input));
        host.Recover(new("resize", "lost", OutputLoss.Surface), Full, Theme, Empty);
        Assert.Empty(retired);
        host.Recover(new("upload", "lost"), Full, Theme, Empty);
        Assert.Single(retired);
        Assert.Equal(1, targets[0].Closed);
        Assert.Throws<OutputUnavailable>(() => host.Recover(new("submit", "lost"), Full, Theme, Empty));
        Assert.Equal(2, targets.Count);
        Assert.Equal(targets, retired);
        Assert.All(targets, target => Assert.Equal(1, target.Closed));
        Assert.Null(host.Active);
        Assert.Equal(1, stream.Current!.Version);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LastRetryCanRecoverAndCancellationStopsFurtherAttempts(bool cancel)
    {
        var stream = new SceneSession();
        await stream.ConfirmAsync(stream.BeginSession(), 1, Area, _ => Task.FromResult(Input));
        var targets = new List<Target>();
        SurfaceHost? owner = null;
        using var host = owner = new SurfaceHost(stream, OutputMode.Auto, (api, _) =>
        {
            var target = new Target(api);
            targets.Add(target);
            if (targets.Count == 1) target.OnDraw = () => throw new OutputFault("draw", "lost");
            if (targets.Count is 2 or 3) target.OnVerify = () =>
            {
                if (cancel) owner!.RequestClose();
                throw new OutputFault("verify", "lost");
            };
            return target;
        });
        host.Open([]);
        if (cancel)
        {
            Assert.Throws<OperationCanceledException>(() => host.Paint(Theme, Empty));
            Assert.Equal(2, targets.Count);
            Assert.All(targets, t => Assert.Equal(1, t.Closed));
        }
        else
        {
            Assert.True(host.Paint(Theme, Empty));
            Assert.Equal(4, targets.Count);
            Assert.Single(targets.Last().Frames);
            Assert.All(targets.Take(3), t => Assert.Equal(1, t.Closed));
        }
        Assert.All(targets, t => Assert.Equal(OutputMode.Vulkan, t.Api));
    }

    [Fact]
    public async Task FailedRecoveryAndReserveStopWithoutNewTurn()
    {
        var session = new SceneSession();
        long generation = session.BeginSession();
        await session.ConfirmAsync(generation, 1, Area, _ => Task.FromResult(Input));
        var targets = new List<Target>();
        using var host = new SurfaceHost(session, OutputMode.Auto, (api, _) =>
        {
            var target = new Target(api) { OnDraw = () => throw new OutputFault("draw", "lost") };
            targets.Add(target);
            return target;
        });
        host.Open([]);
        Assert.Throws<OutputUnavailable>(() => host.Paint(Theme, Empty));
        Assert.Null(host.Active);
        Assert.Equal([OutputMode.Vulkan, OutputMode.Vulkan, OutputMode.Vulkan, OutputMode.Vulkan, OutputMode.OpenGL],
            targets.Select(t => t.Api).ToArray());
        Assert.All(targets, t => Assert.Equal(1, t.Closed));
        Assert.Equal(generation, session.Current!.Generation);
        Assert.Equal(1, session.Current.Version);
    }

    [Theory]
    [InlineData(1280, 720, 1)]
    [InlineData(960, 540, 1.5)]
    [InlineData(1024, 768, 1)]
    [InlineData(997, 563, 1.5)]
    public async Task LatestGeometryWins(double width, double height, double dpi)
    {
        var session = new SceneSession();
        await session.ConfirmAsync(session.BeginSession(), 1, Area, _ => Task.FromResult(Input));
        var target = new Target(OutputMode.OpenGL);
        using var host = new SurfaceHost(session, OutputMode.OpenGL, (_, _) => target);
        host.Open([]);
        Assert.False(host.Resize(1, default, Theme, Empty));
        Assert.False(host.Paint(Theme, Empty));
        GameViewport view = new(width, height, dpi, dpi);
        Assert.True(host.Resize(3, view, Theme, Empty));
        Assert.False(host.Resize(2, default, Theme, Empty));
        Assert.False(host.Resize(4, view, Theme, Empty));
        var p = Assert.Single(target.Frames).Projection;
        foreach (var (x,y) in new[] { (0,0), (1280,720), (640,360), (1120,410), (185,572) })
        {
            var projected = p.Pixels(new(x,y,0,0));
            var q = view.ToLogical(Math.Round(projected.X)/dpi, Math.Round(projected.Y)/dpi);
            Assert.InRange(Math.Abs(q.X-x)*view.RasterScale, 0, 1);
            Assert.InRange(Math.Abs(q.Y-y)*view.RasterScale, 0, 1);
        }
        if (view.Top > 0) Assert.True(view.ToLogical(0,0).Y < 0);
        Assert.Equal(view == Full ? 0 : 1, target.Resizes);
    }
}
