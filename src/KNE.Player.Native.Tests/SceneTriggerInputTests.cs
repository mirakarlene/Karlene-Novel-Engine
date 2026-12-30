// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Sdl;
using Xunit;

namespace KNE.Player.Native.Tests;

public sealed class SceneTriggerInputTests
{
    private static SceneTriggerInput Arm(params TriggerData[] triggers)
    {
        SceneTriggerInput input = new();
        input.Update(1, StorySnapshot.Empty with { Triggers = [.. triggers] });
        return input;
    }

    private static WindowInput Key(int scan) => new(WindowAction.Key) { ScanCode = scan };
    private static TimeSpan Ms(int value) => TimeSpan.FromMilliseconds(value);

    [Fact]
    public void ChordsAndSequencesTrackReleasesAndIgnoreRepeats()
    {
        var input = Arm(new TriggerData { Keys="Control+E" }, new TriggerData { Kind="sequence", Keys="A,B" });
        input.Key(Key(224), default);
        Assert.True(input.Key(Key(8), default));
        Assert.Equal("Ctrl+E", input.Take()?.Keys);
        input.Release(Key(224) with { Action=WindowAction.KeyUp });
        input.Release(Key(8) with { Action=WindowAction.KeyUp });
        input.Key(Key(4), default);
        input.Release(Key(4) with { Action=WindowAction.KeyUp });
        input.Key(Key(5) with { Repeat=true }, default);
        Assert.Null(input.Take());
        Assert.True(input.Key(Key(5), default));
        Assert.Equal("A,B", input.Take()?.Keys);
    }

    [Fact]
    public void LongPressRunsOncePerThresholdAndCancelsOnBlurOrRelease()
    {
        TriggerData hold = new() { Kind="long_press", Keys="E", HoldSeconds=.2 };
        var input = Arm(hold, hold, hold with { HoldSeconds=.4 });
        input.Key(Key(8), default);
        Assert.Equal(Ms(200), input.Deadline);
        input.Tick(Ms(199));
        Assert.Null(input.Take());
        input.Tick(Ms(201));
        Assert.Equal(.2, input.Take()?.Elapsed);
        Assert.Null(input.Take());
        input.Release(Key(8) with { Action=WindowAction.KeyUp });
        input.Key(Key(8), Ms(250));
        input.Blur();
        input.Tick(Ms(700));
        Assert.Null(input.Deadline);
        Assert.Null(input.Take());
    }

    [Fact]
    public void PointerCoalescesMotionAndOnlyEntersZoneOnce()
    {
        var input = Arm(new TriggerData { Kind="pointer_move" }, new TriggerData { Kind="pointer_enter_zone" });
        input.Mouse(new(WindowAction.Move), default, 200, 200);
        input.Mouse(new(WindowAction.Move), default, 100, 50);
        input.Mouse(new(WindowAction.Move), default, 99, 50);
        Assert.Equal(99, input.Take()!.X);
        Assert.Equal(100, input.Take()!.PreviousX);
        input.Mouse(new(WindowAction.Move), default, 98, 50);
        Assert.Equal("pointer_move", input.Take()?.Kind);
        Assert.Null(input.Take());
    }

    [Fact]
    public void DoubleClickSuppressesSingleAndVisitDiscardsPending()
    {
        TriggerData click = new() { Kind="double_click" };
        var input = Arm(click, new TriggerData { Kind="hotspot" });
        void Click(int ms)
        {
            input.Mouse(new(WindowAction.Press), Ms(ms), 20, 20);
            input.Mouse(new(WindowAction.Release), Ms(ms+20), 20, 20);
        }
        Click(0);
        Assert.Null(input.Take());
        Click(100);
        Assert.Equal("double_click", input.Take()?.Kind);
        input.Tick(Ms(600));
        Assert.Null(input.Take());
        Click(800);
        input.Tick(Ms(1200));
        Assert.Equal("hotspot", input.Take()?.Kind);
        Click(1300);
        input.Update(2, StorySnapshot.Empty with { Triggers = [click] });
        Assert.Null(input.Take());
        Assert.Null(input.Deadline);
    }

    [Fact]
    public void GestureAndWheelKeepButtonAndDirection()
    {
        var input = Arm(new TriggerData { Kind="gesture", Mode="right", MouseButton="middle" },
            new TriggerData { Kind="wheel", Mode="down" });
        input.Mouse(new(WindowAction.Press) { MiddleButton=true }, default, 10, 30);
        input.Mouse(new(WindowAction.Move), default, 50, 30);
        input.Mouse(new(WindowAction.Release) { MiddleButton=true }, default, 90, 30);
        Assert.Equal(new SessionCommand.Trigger("gesture","right","middle"),input.Take());
        input.Mouse(new(WindowAction.Wheel, Steps:1), default, 0, 0);
        Assert.Null(input.Take());
        input.Mouse(new(WindowAction.Wheel, Steps:-1), default, 0, 0);
        Assert.Equal("down",input.Take()?.Button);
    }

    [Fact]
    public void ResizeDebouncesAndClipboardCarriesOnlyOperation()
    {
        var input = Arm(new TriggerData { Kind="resize" }, new TriggerData { Kind="clipboard", Mode="paste" });
        input.Resize(default, 600, 300);
        input.Resize(Ms(100), 640, 320);
        input.Tick(Ms(250));
        Assert.Null(input.Take());
        input.Tick(Ms(350));
        Assert.Equal(new SessionCommand.Trigger("resize",Button:"finished",X:640,Y:320),input.Take());
        input.Key(Key(25) with { Control=true }, default);
        Assert.Equal(new SessionCommand.Trigger("clipboard", Button:"paste"),input.Take());
    }
}
