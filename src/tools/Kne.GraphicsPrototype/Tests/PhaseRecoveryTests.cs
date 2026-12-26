// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO.Compression;
using KNE.Graphics.Abstractions;
using Xunit;

namespace Kne.GraphicsPrototype.Tests;

public sealed class PhaseRecoveryTests
{
    [Theory]
    [InlineData("cadence.zip", true)]
    [InlineData("period-outlier.zip", false)]
    public void ReplayRecordedVrrDeadlinesWithoutPhaseJumps(string file, bool staleBlanks)
    {
        // Replay the actual scheduler inputs in order, including warmup.
        // Old targets are evidence of the original defect, not new inputs.
        using var archive = ZipFile.OpenRead(Path.Combine(AppContext.BaseDirectory, "inputs", file));
        var entry = Assert.Single(archive.Entries, x => x.FullName.Replace('\\', '/') == "60a-FIFO-dwm/phase.csv");
        using var stream = entry.Open();
        using var reader = new StreamReader(stream);
        Assert.Equal("now,deadline,blank,period,target", reader.ReadLine());
        var pacer = new AnimationPacer();
        long? recorded = null, corrected = null;
        long largest = 0, original = 0;
        int losses = 0, recoveries = 0, outliers = 0;
        bool? fresh = null;
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split(',').Select(long.Parse).ToArray();
            long now = fields[0], deadline = fields[1];
            var display = new DisplayCadence(fields[2], fields[3]);
            if (display.Period == 87023) outliers++;
            bool valid = display.IsCurrent(now);
            if (fresh == false && valid) recoveries++;
            if (fresh == true && !valid) losses++;
            fresh = valid;
            long next = pacer.Wake(display, deadline, now) - deadline;
            long old = fields[4] - deadline;
            Assert.InRange(next, 0, display.Period - 1);
            if (corrected.HasValue)
            {
                original = Math.Max(original, Math.Abs(old - recorded!.Value));
                largest = Math.Max(largest, Math.Abs(next - corrected.Value));
            }
            recorded = old;
            corrected = next;
        }
        if (staleBlanks) Assert.True(losses >= 14 && recoveries >= 13);
        else Assert.Equal(15, outliers);
        Assert.True(original > 75000);
        Assert.InRange(largest, 0, 500);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    public void LostSamplesDecayAndReacquireOnFixed120Hz(int fps)
    {
        const long start = 10_000_000, period = 83333;
        var pacer = new AnimationPacer();
        long? last = null;
        for (int i = 1; i <= 600; i++)
        {
            long deadline = start + i * TimeSpan.TicksPerSecond / fps;
            long now = deadline - 100000;
            // Lose the source, then get stale timestamps before a fresh
            // scan returns. The new phase is close to the end of a scan.
            var display = i switch
            {
                <= 120 => new DisplayCadence(deadline - period, period),
                <= 240 => default,
                <= 320 => new DisplayCadence(now - 6000000, period),
                _ => new DisplayCadence(deadline - period + 30000, period)
            };
            long wake = pacer.Wake(display, deadline, now);
            long offset = wake - deadline;
            Assert.InRange(offset, 0, period - 1);
            if (last.HasValue) Assert.InRange(Math.Abs(offset - last.Value), 0, 500);
            Assert.Equal(wake, pacer.Wake(display, deadline, now));
            if (i == 120 || i == 600) Assert.Equal(display.Align(deadline, now), wake);
            if (i is 240 or 320) Assert.Equal(0, offset);
            last = offset;
        }
    }

    [Fact]
    public void FirstValidSampleDuringPlaybackDoesNotStartANewClock()
    {
        var pacer = new AnimationPacer();
        const long start = 10000000, step = 166667;
        Assert.Equal(start + step, pacer.Wake(default, start + step, start));
        long now = start + step;
        var display = new DisplayCadence(now, 83333);
        Assert.Equal(now + step + 500, pacer.Wake(display, now + step, now));
        // A timeout or another user event may rearm the same frame.
        Assert.Equal(now + step + 500, pacer.Wake(default, now + step, now + 100));
        Assert.Equal(now + 2 * step, pacer.Wake(default, now + 2 * step, now + step));
    }

    [Fact]
    public void OneCachedOutlierCannotSwitchToAFractionalGrid()
    {
        var pacer = new AnimationPacer();
        const long step = 166667;
        long now = 20_000_000;
        long initial = pacer.Wake(new(now, 83333), now + step, now) - now - step;
        var noisy = new DisplayCadence(now + step, 87023);
        for (int i = 0; i < 15; i++)
        {
            now += step;
            Assert.Equal(now + step + initial, pacer.Wake(noisy, now + step, now));
        }
        now += step;
        var stable = new DisplayCadence(now - 30000, 83337);
        long next = pacer.Wake(stable, now + step, now) - now - step;
        Assert.InRange(Math.Abs(next - initial), 0, 500);

        // A genuine change to 144 Hz must still yield alternating
        // two/three-scan intervals after an independent confirmation.
        now += step;
        Assert.Equal(now + step + next, pacer.Wake(new(now, 69444), now + step, now));
        now += step;
        var confirmed = new DisplayCadence(now, 69444);
        for (int i = 0; i < 10; i++, now += step)
            Assert.Equal(confirmed.Align(now + step, now), pacer.Wake(confirmed, now + step, now));
    }

    [Fact]
    public void PauseAndRealRefreshChangeDiscardTheOldPhase()
    {
        var pacer = new AnimationPacer();
        long now = 10_000_000;
        pacer.Wake(new(now, 83333), now + 166667, now);
        now += 166667;
        var changed = new DisplayCadence(now, 166667);
        Assert.Equal(changed.Align(now + 166667, now), pacer.Wake(changed, now + 166667, now));
        now += TimeSpan.TicksPerSecond;
        var resumed = new DisplayCadence(now - 50000, 166667);
        Assert.Equal(resumed.Align(now + 166667, now), pacer.Wake(resumed, now + 166667, now));
        Assert.Equal(now - 1, pacer.Wake(resumed, now - 1, now));
        Assert.Equal(now + 166667, pacer.Wake(default, now + 166667, now));
    }
}
