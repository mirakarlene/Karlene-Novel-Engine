// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Concurrent;
using System.Diagnostics.Tracing;
using System.Text.Json;
using Xunit;

namespace KNE.Tests;

public sealed class DiagnosticsContractTests
{
    [Fact]
    public void ParallelChildrenKeepTheirParentAndDistinctIdsAcrossTraces()
    {
        var samples = new ConcurrentQueue<StartupTiming>();
        var trace = new StartupTrace(samples.Enqueue);
        using (var root = trace.Stage("root"))
        {
            root.Detail = "detail";
            Parallel.For(0, 64, i =>
            {
                using var child = root.Children.Stage($"child-{i}");
            });
        }
        using (new StartupTrace(samples.Enqueue).Stage("next")) { }

        var stages = samples.ToArray();
        Assert.Equal(66, stages.Length);
        Assert.Equal(stages.Length, stages.Select(s => s.Id).Distinct().Count());
        var parent = stages[^2];
        Assert.Equal("root", parent.Name);
        Assert.Equal("detail", parent.Detail);
        Assert.Equal(0, parent.ParentId);
        Assert.Equal(0, stages[^1].ParentId);
        Assert.All(stages, s => Assert.NotEqual(0, s.Id));
        Assert.All(stages[..^2], child =>
        {
            Assert.Equal(parent.Id, child.ParentId);
            Assert.InRange(child.Start, parent.Start, parent.End);
            Assert.InRange(child.End, child.Start, parent.End);
        });
    }

    [Fact]
    public void PhasesCloseThePreviousStageAndAllowDisabledTracing()
    {
        var samples = new List<StartupTiming>();
        using (var phases = new StartupPhases(new StartupTrace(samples.Add)))
        {
            phases.Begin("load");
            using (phases.Children!.Stage("file")) { }
            phases.Begin("run");
            Assert.Equal(["file", "load"], samples.Select(s => s.Name));
            Assert.Equal(samples[1].Id, samples[0].ParentId);
        }
        Assert.Equal("run", samples[2].Name);
        Assert.True(samples[2].Start >= samples[1].End);
        using var disabled = new StartupPhases(null);
        disabled.Begin("ignored");
        Assert.Null(disabled.Children);
    }

    [Fact]
    public void WorkerCanReadAndWriteThePreviousStartupTimingsEnvelope()
    {
        // Serialized by 3254feb before StartupTiming left the host assembly.
        const string wire = """
            {"Type":"startup_timings","Id":91,"Text":null,"Snapshot":null,"Checkpoint":null,"Error":null,"ErrorType":null,"Report":null,"InputHandled":false,"SystemCall":null,"StartupTimings":[{"Name":"warm","Start":100,"End":200,"StartWorkingSet":300,"EndWorkingSet":400,"Id":6,"ParentId":3,"Detail":"ok"}]}
            """;
        var message = JsonSerializer.Deserialize<WorkerMessage>(wire)!;
        Assert.Equal("startup_timings", message.Type);
        Assert.Equal(91, message.Id);
        Assert.Equal(new StartupTiming("warm", 100, 200, 300, 400, 6, 3, "ok"), Assert.Single(message.StartupTimings!));
        Assert.Equal(wire, JsonSerializer.Serialize(message));
        Assert.DoesNotContain("StartupTimings", JsonSerializer.Serialize(new WorkerMessage("result")));
    }

    private sealed class Listener : EventListener;

    [Fact]
    public void EventPipeKeepsProviderIdentityKeywordAndTypedPayloads()
    {
        using var listener = new Listener();
        using (RuntimeProfile.Measure("initialize")) { }
        var source = Assert.Single(EventSource.GetSources(), s => s.Name == "KNE-Runtime");
        Assert.Equal(new Guid("e8167ecf-d373-5fe6-a2af-3d4ff54e3be4"), source.Guid);
        Assert.Equal("KNE.Diagnostics", source.GetType().Assembly.GetName().Name);
        var events = new ConcurrentQueue<EventWrittenEventArgs>();
        listener.EventWritten += (_, e) => events.Enqueue(e);
        listener.EnableEvents(source, EventLevel.Informational, (EventKeywords)1);
        Assert.True(RuntimeProfile.Enabled);
        const long id = 4_294_967_297;
        using (RuntimeProfile.Measure("worker.request", "start", 12, id, 42)) { }
        using (RuntimeProfile.MeasureMessage("result", id, "Я🙂")) { }
        RuntimeProfile.RecordPosition(id, "scene.krl", 7, "node");
        listener.DisableEvents(source);

        // Ignore unrelated frames from background renderers in this process.
        var entries = events.Where(e => e.Payload?.Contains(id) == true).ToArray();
        Assert.Equal(3, entries.Length);
        Assert.All(entries, e =>
        {
            Assert.Equal(EventLevel.Informational, e.Level);
            Assert.Equal((EventKeywords)1, e.Keywords & (EventKeywords)1);
            Assert.Equal(0, e.Version);
        });
        CheckStage(entries[0], "worker.request", "start", 12, 42);
        CheckStage(entries[1], "worker.write", "result", 7, 0); // UTF-8 bytes + LF
        Assert.Equal(2, entries[2].EventId);
        Assert.Equal("ScriptPosition", entries[2].EventName);
        Assert.Equal(["requestId", "file", "line", "node"], entries[2].PayloadNames!);
        Assert.Equal(new object[] { id, "scene.krl", 7, "node" }, entries[2].Payload!);

        static void CheckStage(EventWrittenEventArgs e, string phase, string detail, long bytes, int pid)
        {
            Assert.Equal(1, e.EventId);
            Assert.Equal("Stage", e.EventName);
            Assert.Equal(["phase", "detail", "milliseconds", "bytes", "requestId", "workerPid"], e.PayloadNames!);
            double elapsed = Assert.IsType<double>(e.Payload![2]);
            Assert.True(elapsed >= 0);
            Assert.Equal(new object[] { phase, detail, elapsed, bytes, id, pid }, e.Payload);
        }
    }
}
