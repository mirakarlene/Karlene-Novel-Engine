// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


namespace KNE.Editor.UI;

internal struct EditorFrameClock
{
    private long next;
    private int rate;

    internal bool TryStart(long now,long frequency,int framesPerSecond)
    {
        if (framesPerSecond<=0)
        {
            rate=0;
            return true;
        }

        bool continuing=rate==framesPerSecond;
        if (continuing && now<next) return false;

        // Sleep(1) often wakes a fraction of a millisecond late. Advancing
        // from that wakeup every time turns a 60 Hz limit into ~57 Hz.
        // Keep the schedule for ordinary jitter, but never replay a backlog
        // after a stall, idle period or change of the requested frame rate.
        long period=frequency/framesPerSecond;
        next=(continuing && now-next<=period/4 ? next : now)+period;
        rate=framesPerSecond;
        return true;
    }
}
