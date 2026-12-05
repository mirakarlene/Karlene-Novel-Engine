// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Text;

namespace KNE;

/// <summary>Opt-in EventPipe/ETW timings for the player and its Lua worker.</summary>
[EventSource(Name = "KNE-Runtime")]
internal sealed class RuntimeProfile : EventSource
{
    private static readonly RuntimeProfile Log = new();
    public static class Keywords
    {
        public const EventKeywords Measurements = (EventKeywords)1;
    }

    [NonEvent]
    internal static Timing Measure(string phase, string detail = "", long bytes = 0, long requestId = 0, int workerPid = 0) =>
        Enabled ? new(Stopwatch.GetTimestamp(), phase, detail, bytes, requestId, workerPid) : default;

    private static bool Enabled => Log.IsEnabled(EventLevel.Informational, Keywords.Measurements);

    [NonEvent]
    internal static Timing MeasureMessage(string type, long id, string payload) =>
        Enabled ? Measure("worker.write", type, Encoding.UTF8.GetByteCount(payload) + 1L, id) : default;

    [Event(1, Level = EventLevel.Informational, Keywords = Keywords.Measurements)]
    public void Stage(string phase, string detail, double milliseconds, long bytes, long requestId, int workerPid) =>
        WriteEvent(1, phase, detail, milliseconds, bytes, requestId, workerPid);

    [Event(2, Level = EventLevel.Informational, Keywords = Keywords.Measurements)]
    public void ScriptPosition(long requestId, string file, int line, string node) =>
        WriteEvent(2, requestId, file, line, node);

    [NonEvent]
    internal static void RecordPosition(long requestId, PreviewLocation? location)
    {
        if (Enabled && location != null)
            Log.ScriptPosition(requestId, location.File, location.Line, location.NodeId ?? "");
    }

    [NonEvent]
    internal static void RecordResource(string phase, string backend, long bytes)
    {
        if (Enabled) Log.Stage(phase, backend, 0, bytes, 0, 0);
    }

    [NonEvent]
    internal static void RecordElapsed(string phase, string detail, long started)
    {
        if (Enabled) Log.Stage(phase, detail, Stopwatch.GetElapsedTime(started).TotalMilliseconds, 0, 0, 0);
    }

    internal readonly record struct Timing(long Started, string Phase, string Detail, long Bytes, long RequestId, int WorkerPid) : IDisposable
    {
        public void Dispose()
        {
            if (Started != 0)
                Log.Stage(Phase, Detail, Stopwatch.GetElapsedTime(Started).TotalMilliseconds, Bytes, RequestId, WorkerPid);
        }
    }
}
