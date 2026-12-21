// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.Text;
using KNE.Tests.Compatibility;
using Xunit;

namespace KNE.Tests.Phase3;

internal sealed class MeasurementFactAttribute : FactAttribute
{
    public MeasurementFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KNE_PHASE3_MEASURE")))
            Skip = "Set KNE_PHASE3_MEASURE to a new TSV file for an isolated performance run.";
    }
}

public sealed class SessionMeasurements
{
    [MeasurementFact]
    public async Task WarmCommands()
    {
        string path = Environment.GetEnvironmentVariable("KNE_PHASE3_MEASURE")!;
        using var output = new StreamWriter(new FileStream(path, FileMode.CreateNew));
        output.WriteLine("pair\tarm\trun\tcommand\tclient_ms\tlogic_ms\tsent\treceived\tworker_ws\tworker_private\tallocated");
        // A/A pairs alternate the order of identical runs. Every arm starts with
        // a fresh directory, a new worker and ten complete warm-up sequences.
        for (int pair = 1; pair <= 5; pair++)
        foreach (char arm in pair % 2 == 1 ? "AB" : "BA")
        {
            using var copy = new CompatibilityProject("B");
            var project = await copy.LoadAsync();
            var initial = await SessionTests.Initial(project);
            var store = new GameSaveStore(copy.Root);
            var services = new GameSystemServices(project, store);
            await using var wire = new WireSession(project, true, false, capture: false);
            var rows = new StringBuilder();
            for (int run = -10; run < 30; run++)
            {
                async Task<WorkerMessage> Call(WorkerRequest request, string? name = null)
                {
                    long allocated = GC.GetTotalAllocatedBytes(precise: true);
                    var result = await wire.Send(request, services);
                    Add(name ?? request.Command, result.Milliseconds, allocated,
                        result.Result.Snapshot!.LogicMilliseconds, result.Sent, result.Received);
                    return result.Result;
                }

                void Add(string name, double elapsed, long start, double? logic = null, long? sent = null, long? received = null)
                {
                    if (run < 0) return;
                    long allocated = GC.GetTotalAllocatedBytes(precise: true) - start;
                    var worker = wire.Worker;
                    worker.Refresh();
                    rows.AppendLine(FormattableString.Invariant(
                        $"{pair}\t{arm}\t{run}\t{name}\t{elapsed:F6}\t{logic:F6}\t{sent}\t{received}\t{worker.WorkingSet64}\t{worker.PrivateMemorySize64}\t{allocated}"));
                }

                await Call(new(0, "restore", Checkpoint: initial));
                await Call(new(0, "tick", Seconds: 1.75), "tick1");
                await Call(new(0, "tick", Seconds: .25), "tick2");
                var history = new GameRollbackHistory(4);
                history.Push((await Call(new(0, "capture"))).Checkpoint!);
                var input = await Call(new(0, "input", Text: "Мира"));
                Assert.Equal("Lua:2:Мира", input.Snapshot!.Story.Text);
                var point = (await Call(new(0, "checkpoint"))).Checkpoint! with { DialogueJournal = input.DialogueJournal };
                var saved = history.Attach(point);
                long before = GC.GetTotalAllocatedBytes(precise: true);
                long start = Stopwatch.GetTimestamp();
                await store.SaveAsync("profile", saved);
                Add("write", Stopwatch.GetElapsedTime(start).TotalMilliseconds, before);
                before = GC.GetTotalAllocatedBytes(precise: true);
                start = Stopwatch.GetTimestamp();
                var loaded = await store.LoadAsync("profile");
                Add("read", Stopwatch.GetElapsedTime(start).TotalMilliseconds, before);
                await Call(new(0, "advance"));
                await Call(new(0, "restore", Checkpoint: loaded), "resume");
                history.Restore(loaded);
                var rollback = await Call(new(0, "restore", Checkpoint: history.Peek()), "rollback");
                Assert.Equal("input", rollback.Snapshot!.Story.Kind);
            }
            await output.WriteAsync(rows.ToString());
        }
    }

    [MeasurementFact]
    public async Task GrowingHistory()
    {
        string path = Environment.GetEnvironmentVariable("KNE_PHASE3_MEASURE")! + ".history";
        using var output = new StreamWriter(new FileStream(path, FileMode.CreateNew));
        output.WriteLine("pair\tarm\tline\tcommand\tclient_ms\tlogic_ms\tsent\treceived\tworker_ws\tworker_private");
        for (int pair = 1; pair <= 5; pair++)
        foreach (char arm in pair % 2 == 1 ? "AB" : "BA")
        {
            using var copy = new CompatibilityProject("D");
            var project = await copy.LoadAsync();
            var host = new GameSystemServices(project);
            await using var wire = new WireSession(project, true, false, capture: false);
            await wire.Send(new(0, "start"), host);
            await wire.Send(new(0, "choose", 1), host);
            // After each growing journal also probe a capture with no new line.
            // That isolates the cost of the history carried by the checkpoint itself.
            for (int line = 2; line <= 200; line++)
            {
                foreach (string command in new[] { "advance", "capture" })
                {
                    var x = await wire.Send(new(0, command), host);
                    var snapshot = x.Result.Snapshot!;
                    Assert.Equal($"Строка {line}", snapshot.Story.Text);
                    Assert.Equal(command == "advance", x.Result.DialogueJournal != null);
                    wire.Worker.Refresh();
                    output.WriteLine(FormattableString.Invariant(
                        $"{pair}\t{arm}\t{line}\t{command}\t{x.Milliseconds:F6}\t{snapshot.LogicMilliseconds:F6}\t{x.Sent}\t{x.Received}\t{wire.Worker.WorkingSet64}\t{wire.Worker.PrivateMemorySize64}"));
                }
            }
        }
    }
}
