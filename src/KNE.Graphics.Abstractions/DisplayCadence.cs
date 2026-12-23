// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE.Graphics.Abstractions;

// Absolute times share the host monotonic epoch, in 100 ns units. Only
// animation wakeups are quantized. Never delay a command or a late frame.
public readonly record struct DisplayCadence(long Blank, long Period)
{
    public bool IsCurrent(long now) => Period is >= 10000 and <= 500000 &&
        Blank > 0 && Blank - now <= Period && now - Blank <= TimeSpan.TicksPerSecond/2;

    public long Align(long deadline, long now)
    {
        if (deadline <= now || !IsCurrent(now)) return deadline;
        // Start after the scan boundary, leaving most of a refresh for
        // rendering and queue submission. At 120 Hz a 60 Hz producer
        // wakes on alternate scans rather than racing the compositor.
        long delay = (Blank - deadline + Period/2) % Period;
        return checked(deadline + (delay < 0 ? delay + Period : delay));
    }
}

// Keep the phase of a steady stream continuous across new DWM samples.
// With variable refresh, qpcVBlank may jump by several milliseconds even
// while qpcRefreshPeriod stays constant. Never inject that jump into a
// 60 Hz producer or try to catch up after an idle gap.
public sealed class AnimationPacer
{
    private long previous, offset, period;

    public long Wake(DisplayCadence display, long deadline, long now)
    {
        if (deadline <= now || !display.IsCurrent(now))
        {
            previous = 0;
            return deadline;
        }
        long target = display.Align(deadline, now) - deadline;
        long step = deadline - previous;
        long refresh = display.Period;
        if (previous != 0 && period == refresh && step >= 0 && step <= TimeSpan.TicksPerSecond/10)
        {
            if (step == 0) return deadline + offset;
            // Only slew an integral number of display intervals. A 60 Hz
            // stream on a 144 Hz display needs alternating 2/3 scan steps.
            long scans = (step + refresh/2) / refresh;
            if (scans > 0 && Math.Abs(scans * refresh - step) <= refresh/100)
            {
                long change = target - offset;
                if (Math.Abs(change) > refresh/2) change -= Math.Sign(change) * refresh;
                // Limit the correction to 50 µs per tick. Staying within
                // this scan also prevents crossing the animation deadline.
                target = Math.Clamp(offset + Math.Clamp(change, -500, 500), 0, refresh - 1);
            }
        }
        (previous, offset, period) = (deadline, target, refresh);
        return deadline + offset;
    }
}
