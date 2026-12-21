// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using Xunit;

namespace KNE.Tests.Phase3;

public sealed class ProgramMeasurements
{
    [MeasurementFact]
    public async Task OpeningAndFirstDeferredGraph()
    {
        using var fixture = new TempProject();
        // Keep the explicit project_diagnostics() integrity scan out of this workload.
        fixture.Write("game/scripts/gamelogic.lua", "-- empty");
        fixture.Write("game/scenes/main.krl", "function main() d(nil,'entry') call_scene(chapter_0) end");
        for (int i = 0; i < 40; i++)
        {
            var graph = VisualScript.Create();
            graph.FunctionName = "chapter_" + i;
            graph.Nodes[1].Text = "graph " + i;
            fixture.Write("chapter_" + i + ".knegraph", graph.Serialize());
        }
        var project = await fixture.LoadAsync();
        project.Engine.Performance.Preloading = false;
        string path = Environment.GetEnvironmentVariable("KNE_PHASE3_MEASURE")! + ".opening";
        using var output = new StreamWriter(new FileStream(path, FileMode.CreateNew));
        output.WriteLine("run\tcommand\tclient_ms\tallocated");
        for (int run = -5; run < 20; run++)
        {
            await using var runtime = new LuaRuntime(project, _ => { }, interactive: true, pluginsEnabled: false)
                { UseLoadedProjectFiles = true };
            long bytes = 0, start = 0;
            void Begin()
            {
                bytes = GC.GetTotalAllocatedBytes(precise: true);
                start = Stopwatch.GetTimestamp();
            }
            void End(string command)
            {
                double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                long allocated = GC.GetTotalAllocatedBytes(precise: true) - bytes;
                if (run >= 0)
                    output.WriteLine(FormattableString.Invariant($"{run}\t{command}\t{elapsed:F6}\t{allocated}"));
            }

            Begin();
            runtime.InspectOpening(warmVm: false, trace: null);
            End("inspect");
            Begin();
            await runtime.PrepareOpeningAsync();
            End("prepare");
            Begin();
            await runtime.StartAsync();
            End("start");
            Assert.Equal("entry", runtime.Story.Text);
            Begin();
            await runtime.AdvanceAsync();
            End("first_graph");
            Assert.Equal("graph 0", runtime.Story.Text);
        }
    }
}
