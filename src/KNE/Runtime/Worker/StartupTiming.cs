// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;

namespace KNE;

// Windows exposes the same performance counter to the worker and player processes.
internal sealed record StartupTiming(string Name, long Start, long End);

internal sealed class StartupPhases(Action<StartupTiming>? report) : IDisposable
{
    private StartupTiming? current;

    internal void Begin(string name)
    {
        if (report == null) return;
        long now = Stopwatch.GetTimestamp();
        if (current != null) report(current with { End = now });
        current = new(name, now, 0);
    }

    public void Dispose()
    {
        if (current != null) report!(current with { End = Stopwatch.GetTimestamp() });
    }
}
