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

internal sealed record StartupTiming(string Name, long Start, long End, long StartWorkingSet, long EndWorkingSet,
    int Id, int ParentId, string? Detail = null);

internal sealed class StartupTrace(Action<StartupTiming> report, int parentId = 0)
{
    private static int nextId;

    internal StartupScope Stage(string name) =>
        new(name, StartupSample.Capture(), Interlocked.Increment(ref nextId), parentId, report);

}

internal sealed class StartupScope(string name, StartupSample start, int id, int parentId, Action<StartupTiming> report)
    : IDisposable
{
    internal StartupTrace Children { get; } = new(report, id);
    internal string? Detail { get; set; }

    public void Dispose()
    {
        var end = StartupSample.Capture();
        report(new(name, start.Timestamp, end.Timestamp, start.WorkingSet, end.WorkingSet, id, parentId, Detail));
    }
}

internal sealed class StartupPhases(StartupTrace? trace) : IDisposable
{
    private StartupScope? current;
    internal StartupTrace? Children => current?.Children;

    internal void Begin(string name)
    {
        current?.Dispose();
        current = trace?.Stage(name);
    }

    public void Dispose() => current?.Dispose();
}
