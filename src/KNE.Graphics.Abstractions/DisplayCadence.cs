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
    private const long MaxCorrection = 500; // 50 µs in host ticks.
    private long previous, offset, period;
    private DisplayCadence pending;

    private static bool SamePeriod(long left, long right) =>
        Math.Abs(left - right) <= right / 1000;

    private static bool WholeScans(long step, long refresh)
    {
        long scans = (step + refresh/2) / refresh;
        return scans > 0 && Math.Abs(scans * refresh - step) <= refresh/100;
    }

    public long Wake(DisplayCadence display, long deadline, long now)
    {
        if (deadline <= now)
        {
            previous = offset = period = 0;
            pending = default;
            return deadline;
        }

        // A missing or stale blank must not set the phase. Keep only the
        // last valid period so we can slew back to the unaligned deadline
        // and still recognize a continuous stream when samples resume.
        bool current = display.IsCurrent(now);
        long refresh = current ? display.Period : period;
        long target = current ? display.Align(deadline, now) - deadline : 0;
        long step = deadline - previous;
        // DWM may report tiny differences in consecutive periods. Allow
        // 0.1% jitter, but start on a fresh grid after a real mode change,
        // a pause or a clock rewind. A cold start has no prior correction.
        bool continuous = previous != 0 && step >= 0 && step <= TimeSpan.TicksPerSecond/10;
        if (continuous && step == 0) return checked(deadline + offset);
        // A single noisy period (e.g. 8.70 ms on a 120 Hz panel) can
        // otherwise force 15 frames onto a spurious fractional grid.
        // Confirm that grid on a second distinct sample. Polling the
        // same cached blank again is not confirmation.
        bool changed = current && period > 0 && !SamePeriod(period, refresh);
        bool confirmed = pending.Blank != display.Blank && SamePeriod(pending.Period, refresh);
        if (continuous && changed && !confirmed && WholeScans(step, period) && !WholeScans(step, refresh))
        {
            pending = display;
            refresh = period;
            target = offset;
        }
        else
        {
            pending = default;
            // Only slew an integral number of display intervals. A 60 Hz
            // stream on a 144 Hz display needs alternating 2/3 scan steps.
            if (continuous && !changed && refresh > 0 && WholeScans(step, refresh))
            {
                // Move towards the actual delay. Wrapping to the nearest
                // scan would pin a zero delay at zero for targets above
                // half a period. Neither endpoint precedes the deadline.
                target = Math.Min(refresh - 1, offset + Math.Clamp(target - offset, -MaxCorrection, MaxCorrection));
            }
        }
        (previous, offset, period) = (deadline, target, refresh);
        return checked(deadline + offset);
    }
}
