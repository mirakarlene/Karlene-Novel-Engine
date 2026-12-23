// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using KNE.Graphics.Abstractions;
using Xunit;

namespace Kne.GraphicsPrototype.Tests;

public sealed class DisplayCadenceTests
{
    [Theory]
    [InlineData(166667)]
    [InlineData(83333)]
    [InlineData(69444)]
    public void AbsoluteDeadlinesStayOnScanGridWithoutDrift(long period)
    {
        const long start = 10_000_000;
        long previous = start;
        for (int i = 1; i <= 600; i++)
        {
            long deadline = start + (i * TimeSpan.TicksPerSecond + 59) / 60;
            long blank = start + (previous - start) / period * period;
            var timing = new DisplayCadence(blank, period);
            long target = timing.Align(deadline, previous);
            Assert.InRange(target - deadline, 0, period - 1);
            Assert.Equal(0, (target - start - period/2) % period);
            Assert.True(target > previous);
            previous = target;
        }
    }

    [Fact]
    public void MissingExpiredAndFutureSamplesPreserveOriginalDeadline()
    {
        const long now = 15_000_000;
        foreach (var clock in new DisplayCadence[]
            { default, new(now, 0), new(1, 83333), new(now+200000, 83333) })
            Assert.Equal(now+100000, clock.Align(now+100000, now));

        var valid = new DisplayCadence(now, 83333);
        Assert.Equal(now-50000, valid.Align(now-50000, now));
        Assert.Equal(now, valid.Align(now, now));
    }

    [Fact]
    public void VariableBlankCannotInjectAFullRefreshIntoSteadyAnimation()
    {
        var pacer = new AnimationPacer();
        const long start = 10_000_000;
        long last = start;
        for (int i = 1; i <= 600; i++)
        {
            long deadline = start + (i * TimeSpan.TicksPerSecond + 59) / 60;
            var display = new DisplayCadence(last - (i * 37133 % 83333), 83333);
            long wake = pacer.Wake(display, deadline, last);
            Assert.InRange(wake - deadline, 0, 83332);
            if (i > 1) Assert.InRange(wake - last, 166166, 167167);
            Assert.Equal(wake, pacer.Wake(display, deadline, last));
            last = wake;
        }
        Assert.Equal(last, pacer.Wake(default, last, last));
        var changed = new DisplayCadence(last, 166667);
        Assert.Equal(changed.Align(last+166667, last), pacer.Wake(changed, last+166667, last));
    }
}
