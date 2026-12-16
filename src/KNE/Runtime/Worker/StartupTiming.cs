// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;

namespace KNE;

// Windows exposes the same performance counter to the worker and player processes.
internal readonly record struct StartupSample(long Timestamp, long WorkingSet)
{
    internal static StartupSample Capture() => new(Stopwatch.GetTimestamp(), Environment.WorkingSet);
}

internal sealed record StartupTiming(string Name, long Start, long End, long StartWorkingSet, long EndWorkingSet)
{
    internal StartupTiming(string name, StartupSample from, StartupSample to)
        : this(name, from.Timestamp, to.Timestamp, from.WorkingSet, to.WorkingSet) { }
}

internal sealed class StartupPhases(Action<StartupTiming>? report) : IDisposable
{
    private string? current;
    private StartupSample start;

    internal void Begin(string name)
    {
        if (report == null) return;
        var now = StartupSample.Capture();
        if (current != null) report(new(current, start, now));
        current = name;
        start = now;
    }

    public void Dispose()
    {
        if (current != null) report!(new(current, start, StartupSample.Capture()));
    }
}
