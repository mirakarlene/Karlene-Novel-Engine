// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;

namespace Kne.GraphicsPrototype.Adapter;

// Input commands are acknowledged by SceneSession before scheduling. Only
// redraw requests can merge. A late host samples the current phase once.
public sealed class FrameSchedule
{
    private readonly int rate;
    private (long Session, long Version, GameViewport View, long Resources, bool Animated)? last;
    private long nextTick;
    private TimeSpan previous;

    public FrameSchedule(int framesPerSecond)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(framesPerSecond, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(framesPerSecond, 1000);
        rate = framesPerSecond;
    }

    public long Missed { get; private set; }
    public TimeSpan Deadline => TimeSpan.FromTicks((nextTick * TimeSpan.TicksPerSecond + rate - 1) / rate);

    public bool Request(TimeSpan now, long session, long version, GameViewport viewport,
        long resources, bool animated, bool restored = false)
    {
        if (now < previous) throw new ArgumentOutOfRangeException(nameof(now));
        previous = now;
        var key = (session, version, viewport, resources, animated);
        if (viewport.Width <= 0 || viewport.Height <= 0)
        {
            last = null;
            return false;
        }
        // Absolute integer deadlines avoid rounding drift and catch-up bursts.
        long tick = checked(now.Ticks * rate) / TimeSpan.TicksPerSecond;
        bool due = animated && tick >= nextTick;
        if (!restored && key == last && !due) return false;
        if (key == last && due) Missed += tick - nextTick;
        last = key;
        nextTick = tick + 1;
        return true;
    }
}
