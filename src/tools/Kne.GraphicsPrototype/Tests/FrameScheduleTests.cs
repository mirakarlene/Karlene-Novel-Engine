// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using Kne.GraphicsPrototype.Adapter;
using Xunit;

namespace Kne.GraphicsPrototype.Tests;

public class FrameScheduleTests
{
    private static readonly GameViewport Full = new(1280, 720, 1, 1);

    [Fact]
    public void StaticOnlyRendersInvalidations()
    {
        var clock = new FrameSchedule(60);
        bool Paint(int v = 1, long revision = 1, bool restore = false, int session = 1) =>
            clock.Request(TimeSpan.Zero, session, v, Full, revision, false, restore);
        Assert.True(Paint());
        Assert.False(Paint());
        Assert.True(Paint(restore: true));
        Assert.True(Paint(2));
        Assert.True(Paint(2, 2));
        Assert.True(Paint(2, 2, session: 2));
        Assert.False(clock.Request(TimeSpan.FromSeconds(10), 2, 2, Full, 2, false));
        Assert.True(clock.Request(TimeSpan.FromSeconds(10), 2, 2, new(960, 540, 1, 1), 2, false));
        Assert.False(clock.Request(TimeSpan.FromSeconds(10), 2, 2, default, 2, true));
        Assert.True(clock.Request(TimeSpan.FromSeconds(10), 2, 2, Full, 2, false));
    }

    [Fact]
    public void OverdueAnimationSkipsTicksButCommandsRemainImmediate()
    {
        var clock = new FrameSchedule(60);
        bool Tick(long ticks, int v = 1) => clock.Request(TimeSpan.FromTicks(ticks), 1, v, Full, 1, true);
        Assert.True(Tick(0));
        Assert.False(Tick(166666));
        Assert.True(Tick(166667));
        Assert.True(Tick(TimeSpan.TicksPerSecond));
        Assert.Equal(58, clock.Missed);
        Assert.False(Tick(TimeSpan.TicksPerSecond));
        Assert.True(Tick(TimeSpan.TicksPerSecond, 2));
        Assert.True(Tick(TimeSpan.TicksPerSecond, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => Tick(0));
    }
}
