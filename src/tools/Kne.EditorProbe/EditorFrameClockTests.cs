// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using KNE.Editor.UI;
using Xunit;

namespace Kne.EditorProbe;

public sealed class EditorFrameClockTests
{
    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(120)]
    [InlineData(144)]
    public void RepeatedLateWakeupsDoNotMoveTheNextDeadline(int rate)
    {
        var clock=new EditorFrameClock();
        const int frequency=72000;
        int period=frequency/rate;
        Assert.True(clock.TryStart(0,frequency,rate));
        for (int i=1;i<=rate*90;i++)
        {
            Assert.False(clock.TryStart(i*period-1,frequency,rate));
            Assert.True(clock.TryStart(i*period+72,frequency,rate));
        }
    }

    [Fact]
    public void LongPauseAndRateChangesResetTheSchedule()
    {
        var clock=new EditorFrameClock();
        Assert.True(clock.TryStart(0,6000,60));
        Assert.True(clock.TryStart(195,6000,60));
        Assert.False(clock.TryStart(200,6000,60));
        Assert.True(clock.TryStart(295,6000,60));
        Assert.True(clock.TryStart(300,6000,120));
        Assert.False(clock.TryStart(349,6000,120));
        Assert.True(clock.TryStart(350,6000,120));
        Assert.True(clock.TryStart(351,6000,0));
        Assert.True(clock.TryStart(352,6000,120));
    }
}
