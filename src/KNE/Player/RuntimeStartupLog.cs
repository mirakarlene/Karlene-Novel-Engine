// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.IO;

namespace KNE;

internal sealed class RuntimeStartupLog
{
    internal const string FileName = "log.txt";
    private static readonly object FileLock = new();
    private readonly long origin = Stopwatch.GetTimestamp();
    private readonly string root;
    private readonly string session = Guid.NewGuid().ToString("N")[..8];
    private int finished;
    private bool unavailable;

    internal RuntimeStartupLog(string root)
    {
        this.root = root;
        Write(FormattableString.Invariant($"00:00.000 Старт рантайма ({DateTimeOffset.UtcNow:O})"));
    }

    internal IDisposable Stage(string name) => new Measurement(this, name, Stopwatch.GetTimestamp());

    internal async Task MeasureAsync(string name, Func<Task> operation)
    {
        using var stage = Stage(name);
        await operation();
    }

    internal void Finish(string status)
    {
        if (Interlocked.Exchange(ref finished, 1) == 0)
            Write($"{Format(Stopwatch.GetElapsedTime(origin))} {status}");
    }

    private void Record(string name, long start)
    {
        Record(new(name, start, Stopwatch.GetTimestamp()));
    }

    internal void Record(StartupTiming timing) =>
        Write(FormattableString.Invariant($"{Format(Stopwatch.GetElapsedTime(origin, timing.Start))}–{Format(Stopwatch.GetElapsedTime(origin, timing.End))} {timing.Name} ({Stopwatch.GetElapsedTime(timing.Start, timing.End).TotalSeconds:F3} с)"));

    private static string Format(TimeSpan value) =>
        FormattableString.Invariant($"{(long)value.TotalMinutes:00}:{value.Seconds:00}.{value.Milliseconds:000}");

    private void Write(string entry)
    {
        lock (FileLock)
        {
            if (unavailable) return;
            try
            {
                string path = PathSafety.ResolveRelative(root, FileName);
                File.AppendAllText(path, $"[{session}] {entry}{Environment.NewLine}");
            }
            // A read-only installation or a path rejected by PathSafety must not prevent startup.
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            {
                unavailable = true;
            }
        }
    }

    private sealed class Measurement(RuntimeStartupLog owner, string name, long start) : IDisposable
    {
        public void Dispose() => owner.Record(name, start);
    }
}
