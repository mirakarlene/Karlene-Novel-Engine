// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Text;

namespace KNE;

/// <summary>Opt-in EventPipe/ETW timings for the player and its Lua worker.</summary>
[EventSource(Name = "KNE-Runtime")]
internal sealed class RuntimeEvents : EventSource
{
    internal static readonly RuntimeEvents Log = new();
    private RuntimeEvents() { }

    public static class Keywords
    {
        public const EventKeywords Measurements = (EventKeywords)1;
    }

    [Event(1, Level = EventLevel.Informational, Keywords = Keywords.Measurements)]
    public void Stage(string phase, string detail, double milliseconds, long bytes, long requestId, int workerPid) =>
        WriteEvent(1, phase, detail, milliseconds, bytes, requestId, workerPid);

    [Event(2, Level = EventLevel.Informational, Keywords = Keywords.Measurements)]
    public void ScriptPosition(long requestId, string file, int line, string node) =>
        WriteEvent(2, requestId, file, line, node);
}

/// <summary>Low-level measurements shared by the player and worker. The event provider stays private to this assembly.</summary>
public static class RuntimeProfile
{
    public static bool Enabled => RuntimeEvents.Log.IsEnabled(EventLevel.Informational, RuntimeEvents.Keywords.Measurements);

    public static Timing Measure(string phase, string detail = "", long bytes = 0, long requestId = 0, int workerPid = 0) =>
        Enabled ? new(phase, detail, bytes, requestId, workerPid) : default;

    // Include the line terminator in the IPC count. Never scan the payload without a listener.
    public static Timing MeasureMessage(string type, long id, string payload) =>
        Enabled ? new("worker.write", type, Encoding.UTF8.GetByteCount(payload) + 1L, id, 0) : default;

    public static void RecordPosition(long requestId, string file, int line, string node)
    {
        if (Enabled) RuntimeEvents.Log.ScriptPosition(requestId, file, line, node);
    }

    public static void RecordResource(string phase, string backend, long bytes)
    {
        if (Enabled) RuntimeEvents.Log.Stage(phase, backend, 0, bytes, 0, 0);
    }

    public static void RecordElapsed(string phase, string detail, long started)
    {
        if (Enabled) RuntimeEvents.Log.Stage(phase, detail, Stopwatch.GetElapsedTime(started).TotalMilliseconds, 0, 0, 0);
    }

    // A default scope is the disabled fast path. Keep it a value type so
    // per-frame using statements need neither a heap allocation nor a delegate.
    public readonly struct Timing : IDisposable
    {
        private readonly long started, bytes, requestId;
        private readonly string phase, detail;
        private readonly int workerPid;

        internal Timing(string phase, string detail, long bytes, long requestId, int workerPid)
        {
            started = Stopwatch.GetTimestamp();
            this.phase = phase;
            this.detail = detail;
            this.bytes = bytes;
            this.requestId = requestId;
            this.workerPid = workerPid;
        }

        public void Dispose()
        {
            if (started != 0)
                RuntimeEvents.Log.Stage(phase, detail, Stopwatch.GetElapsedTime(started).TotalMilliseconds, bytes, requestId, workerPid);
        }
    }
}
