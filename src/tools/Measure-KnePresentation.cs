#:property PublishAot=false
#:project ../KNE.Runtime.Presentation/KNE.Runtime.Presentation.csproj
// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Text.Json;
using KNE;

var rows = JsonSerializer.Deserialize<JsonElement[]>(File.ReadAllText("KNE.Tests/Phase3/Baseline/B.json"))!;
// Replay only the portable part of four confirmed B responses. Decode them
// before sampling so IPC, file access and deserialization stay out of Apply.
var route = new[] { 0, 2, 4, 8 }.Select(i =>
{
    var messages = rows[i].GetProperty("Observation");
    return messages[messages.GetArrayLength() - 1].GetProperty("Snapshot").Deserialize<RuntimeSnapshot>()!;
}).ToArray();
PresentationArea area = new("ru", 1280, 720);
if (!route.Select(s => s.Story.Kind).SequenceEqual(["choice", "choice", "input", "dialogue"]))
    throw new InvalidDataException("Unexpected phase 3 B route.");
var target = new RuntimePresenter();
// Retain the results and format the TSV after the measurements.
var samples = new List<(int Route, int Step, double Us, long Bytes)>(240);
for (int i = -10; i < 30; i++)
{
    long session = target.BeginSession();
    int version = 0;
    foreach (var snapshot in route)
    {
        version++;
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        var update = target.Apply(session, version, snapshot, area)!.Value;
        var us = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        if (i >= 0) samples.Add((i + 1, version, us, bytes));

        // A repaint uses the existing version and samples local time without dispatching a command.
        bytes = GC.GetAllocatedBytesForCurrentThread();
        start = Stopwatch.GetTimestamp();
        var repeated = target.Apply(session, version, snapshot, area)!.Value;
        var frame = repeated.State.Frame(TimeSpan.Zero);
        us = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        if (!ReferenceEquals(update.State, repeated.State) || repeated.Effects != PresentationEffects.None
            || frame != new PresentationFrame(TimeSpan.Zero, null, "", false))
            throw new InvalidDataException();
        if (i >= 0) samples.Add((i + 1, 0, us, bytes));
    }
}
Console.WriteLine("route\tstep\tus\tbytes");
foreach (var (run, step, us, bytes) in samples)
    Console.WriteLine(FormattableString.Invariant($"{run}\t{(step == 0 ? "repeat" : step.ToString())}\t{us}\t{bytes}"));
