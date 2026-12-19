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

// Worker and player exchange this record as JSON. Timestamps are Stopwatch ticks,
// working sets are bytes and parent IDs are local to the reporting process.
public sealed record StartupTiming(string Name, long Start, long End, long StartWorkingSet, long EndWorkingSet,
    int Id, int ParentId, string? Detail = null);

public sealed class StartupTrace
{
    private static int nextId;
    private readonly Action<StartupTiming> report;
    private readonly int parentId;

    public StartupTrace(Action<StartupTiming> report) : this(report, 0) { }

    internal StartupTrace(Action<StartupTiming> report, int parentId)
    {
        this.report = report;
        this.parentId = parentId;
    }

    // Sibling stages may overlap on different threads. Allocate the ID at
    // entry so children can report before the parent has finished.
    public StartupScope Stage(string name) =>
        new(name, StartupSample.Capture(), Interlocked.Increment(ref nextId), parentId, report);
}

public sealed class StartupScope : IDisposable
{
    private readonly string name;
    private readonly StartupSample start;
    private readonly int id, parentId;
    private readonly Action<StartupTiming> report;

    internal StartupScope(string name, StartupSample start, int id, int parentId, Action<StartupTiming> report)
    {
        this.name = name;
        this.start = start;
        this.id = id;
        this.parentId = parentId;
        this.report = report;
        Children = new(report, id);
    }

    public StartupTrace Children { get; }
    public string? Detail { get; set; }

    public void Dispose()
    {
        var end = StartupSample.Capture();
        report(new(name, start.Timestamp, end.Timestamp, start.WorkingSet, end.WorkingSet, id, parentId, Detail));
    }
}

public sealed class StartupPhases(StartupTrace? trace) : IDisposable
{
    private StartupScope? current;
    public StartupTrace? Children => current?.Children;

    public void Begin(string name)
    {
        current?.Dispose();
        current = trace?.Stage(name);
    }

    public void Dispose() => current?.Dispose();
}
