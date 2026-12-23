// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using KNE;
using KNE.Rendering;
using KNE.Graphics.Abstractions;
using Xunit;

namespace Kne.GraphicsPrototype.Tests;

public sealed class TransitionTests
{
    private readonly SceneSession session = new();
    private readonly Recorder target = new();
    private long generation, publication;
    private static readonly GameViewport Full = new(1280,720,1,1);
    private static readonly SceneTheme Theme = new();
    private static readonly SceneResources Assets = SceneResources.Empty;
    private static FrameTransition Mix(DrawingFrame f) => Assert.IsType<FrameTransition>(f.Transition);

    private async Task Publish(long visit, string entry = "none", string exit = "none", double duration = 1,
        bool exited = false, bool reset = false, bool menu = false)
    {
        if (generation == 0 || reset) { generation = session.BeginSession(); publication = 0; }
        var scene = new SceneVisit("scene","main",visit,new()
        {
            InitialState = default, EntryTransition = new(entry,duration), ExitTransition = new(exit,duration)
        }) { Exited = exited };
        var snapshot = new RuntimeSnapshot(new("C",1280,720,"#204060"),
            new(menu ? "completed" : "idle","","",[]) { EndAction = menu ? "menu" : "" },
            SceneSnapshot.Empty with { Scene = scene });
        await session.ConfirmAsync(generation,++publication,new("ru",1280,720),_=>Task.FromResult(snapshot));
    }

    [Fact]
    public void EveryWpfPresetHasTheRecordedDirectionAndPunchOffsets()
    {
        var path = Path.Combine(AppContext.BaseDirectory,"inputs/full/1280/transitions.json");
        var samples = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(path)).GetProperty("samples");
        Assert.Equal(46,samples.GetArrayLength());
        foreach (var row in samples.EnumerateArray())
        {
            string name = row.GetProperty("name").GetString()!;
            var (kind,direction) = SceneTransitions.Resolve(name);
            Assert.Equal(row.GetProperty("Effect").GetString(),kind);
            Assert.Equal(row.GetProperty("Direction").GetString(),direction);
            foreach (var shift in row.GetProperty("offsets").EnumerateArray())
            {
                double phase = shift.GetProperty("progress").GetDouble();
                var rect = SceneTransitions.Between(null,null,name,phase).Front!.Bounds;
                Assert.Equal(shift.GetProperty("X").GetDouble(),rect.X*160,6);
                Assert.Equal(shift.GetProperty("Y").GetDouble(),rect.Y*90,6);
            }
        }
        Assert.Throws<InvalidDataException>(()=>SceneTransitions.Resolve("missing"));
    }

    [Fact]
    public async Task ExitAndEntryUseSeparateDurationsAndIgnoreRepeatedVisit()
    {
        using var player = new ScenePlayback(session,target,60);
        void Draw(int ms) => Assert.True(player.Render(TimeSpan.FromMilliseconds(ms),Full,Theme,Assets));
        await Publish(1,exit:"fade",duration:.5);
        Draw(0);
        await Publish(2,"wipeleft");
        Draw(20);
        Assert.Same(target.Frames[0],Mix(target.Frames[^1]).Front!.Picture);
        Draw(270);
        Assert.Equal(.5,Mix(target.Frames[^1]).Front!.Opacity,6);
        Draw(520);
        Assert.Null(Mix(target.Frames[^1]).Back!.Picture);
        await Publish(2,"wipeleft");
        Draw(1020);
        Assert.Equal(new Rect(.5,0,.5,1),Assert.Single(Mix(target.Frames[^1]).Front!.Clips));
        Draw(1520);
        Assert.Null(target.Frames[^1].Transition);
        Assert.False(player.InTransition);
        Assert.False(player.Render(TimeSpan.FromSeconds(2),Full,Theme,Assets));
    }

    [Fact]
    public async Task ConsecutiveStagesEndOnTheExactTick()
    {
        using var player = new ScenePlayback(session,target,60);
        await Publish(1,exit:"fade",duration:.1);
        Assert.True(player.Render(default,Full,Theme,Assets));
        await Publish(2,"wipeleft",duration:.2);
        Assert.True(player.Render(TimeSpan.FromMilliseconds(20),Full,Theme,Assets));
        Assert.True(player.Render(TimeSpan.FromMilliseconds(320),Full,Theme,Assets));
        Assert.False(player.InTransition);
        Assert.Null(target.Frames[^1].Transition);
    }

    [Fact]
    public async Task InterruptFreezesCompositeAndSkipIsIdempotent()
    {
        using var player = new ScenePlayback(session,target,60);
        void Draw(int ms) => Assert.True(player.Render(TimeSpan.FromMilliseconds(ms),Full,Theme,Assets));
        await Publish(1);
        Draw(0);
        await Publish(2,"dissolve");
        Draw(5);
        Draw(505);
        var half = target.Frames[^1];
        Assert.Equal(.5,Mix(half).Progress);
        await Publish(3,"pushup");
        Draw(510);
        Assert.Same(half,Mix(target.Frames[^1]).Back!.Picture);
        Assert.True(player.SkipTransition());
        Assert.False(player.SkipTransition());
        Draw(511);
        Assert.Null(target.Frames[^1].Transition);
        Assert.False(player.Render(TimeSpan.FromSeconds(3),Full,Theme,Assets));
    }

    [Fact]
    public async Task MinimizeResizeRestoreAndReturnDiscardOnlyObsoleteVisits()
    {
        using var player = new ScenePlayback(session,target,60);
        void Draw(int ms) => Assert.True(player.Render(TimeSpan.FromMilliseconds(ms),Full,Theme,Assets));
        await Publish(1);
        Draw(0);
        await Publish(2,"slideleft",duration:0);
        Draw(1);
        Assert.Null(target.Frames[^1].Transition);
        await Publish(3,"slideleft");
        Draw(2);
        Assert.False(player.Render(TimeSpan.FromMilliseconds(502),default,Theme,Assets));
        Assert.True(player.Render(TimeSpan.FromSeconds(10),new(960,540,1,1),Theme,Assets,restored:true));
        Assert.Equal(.5,Mix(target.Frames[^1]).Progress);
        await Publish(1,"slideleft",reset:true);
        Draw(10001);
        Assert.Null(target.Frames[^1].Transition);
        await Publish(2,"slideleft");
        Draw(10002);
        await Publish(3,menu:true);
        Draw(10003);
        Assert.False(player.InTransition);
        Assert.Null(target.Frames[^1].Transition);
        Assert.Empty(target.Frames[^1].Commands);
    }

    [Fact]
    public async Task InterruptedFadeStartsAtLastCompositeAndExitIsNotRepeated()
    {
        using var player = new ScenePlayback(session,target,60);
        void Draw(int ms) => Assert.True(player.Render(TimeSpan.FromMilliseconds(ms),Full,Theme,Assets));
        await Publish(1,exit:"fade");
        Draw(0);
        await Publish(1,exit:"fade",exited:true);
        Draw(1);
        Draw(1001);
        await Publish(2,"wipeleft");
        Draw(1002);
        Draw(1502);
        var half = target.Frames[^1];
        Assert.Equal(.5,Assert.Single(Mix(half).Front!.Clips).Width);
        await Publish(3,"fade");
        Draw(1503);
        Assert.Same(half,Mix(target.Frames[^1]).Back!.Picture);
        Assert.Equal(0,Mix(target.Frames[^1]).Front!.Opacity);
    }

    [Fact]
    public async Task ExitFlagAndDisabledAnimationRespectVisitPolicy()
    {
        using var player = new ScenePlayback(session,target,60);
        await Publish(1,exit:"dissolve");
        Assert.True(player.Render(default,Full,Theme,Assets));
        await Publish(1,"wipeleft",exited:true);
        Assert.True(player.Render(TimeSpan.FromSeconds(1),Full,Theme,Assets));
        Assert.Same(target.Frames[0],Mix(target.Frames[^1]).Front!.Picture);
        Assert.True(player.Render(TimeSpan.FromSeconds(2),Full,Theme,Assets));
        Assert.False(player.InTransition);
        await Publish(2,"fade");
        Assert.True(player.Render(TimeSpan.FromSeconds(3),Full,Theme with { Animate=false },Assets));
        Assert.False(player.InTransition);
    }
}
