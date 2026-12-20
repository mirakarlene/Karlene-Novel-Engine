// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using KNE.Tests.Compatibility;

namespace KNE.Tests.Phase2;

// Opt-in only. Measurements are evidence for A/A and future paired runs, never test thresholds.
internal static class GraphMeasurements
{
    internal static async Task RunAsync()
    {
        using var copy = new CompatibilityProject("D");
        var project = await copy.LoadAsync();
        string text = File.ReadAllText(project.MainScenePath);
        var graph = VisualScript.Parse(text);
        var large = GraphBoundaryTests.Chain(1000);
        string source = graph.Compile();
        using var shaders = new CompatibilityProject("C");
        var shader = VisualScript.Parse(GraphBaselineTests.Input("nested.kneshader"));
        var result = new List<object>();

        void Measure(string name, Func<object> operation)
        {
            for (int i = 0; i < 5; i++) operation();
            var samples = new List<object>(40);
            for (int i = 0; i < 40; i++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                var value = operation();
                double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                GC.KeepAlive(value);
                samples.Add(new { ms, bytes });
            }
            result.Add(new { name, samples });
        }

        Measure("D.parse", () => VisualScript.Parse(text));
        Measure("D.serialize", graph.Serialize);
        Measure("D.compile", () => graph.Compile());
        Measure("D.preview", () => graph.Compile(editorPreview: true));
        Measure("D.subsystem", () => graph.Compile(subsystem: true));
        // A new catalog per iteration prevents the per-session graph cache from hiding compilation.
        Measure("D.load+frames", () => FrameCatalog.Load(project, GameScripts.Load(project)));
        Measure("D.navigation", () => SceneNavigationSource.Read(source, LuaSource.Functions(source)));
        Measure("1000.compile", () => large.Compile());
        Measure("nested.glsl", () => ShaderGraphCompiler.Compile(shader, shaders.Root));

        // Near the 500-block limit, include both source and editable comment nodes.
        string luaText = string.Concat(Enumerable.Repeat("-- note\nlocal x = 1\n", 200));
        var visual = VisualLua.ParseSource(luaText);
        Measure("lua.parse", () => VisualLua.ParseSource(luaText));
        Measure("lua.compile", () => VisualLua.Compile(visual));
        Measure("lua.map", () => VisualLua.Compile(visual, new Dictionary<string, int>()));

        var analysis = new List<object>();
        for (int i = -1; i < 10; i++)
        {
            // After await the thread may change. The process counter includes test infrastructure.
            long before = GC.GetTotalAllocatedBytes(true);
            long start = Stopwatch.GetTimestamp();
            var report = await ProjectAnalyzer.AnalyzeAsync(copy.Root);
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            long bytes = GC.GetTotalAllocatedBytes(true) - before;
            if (report.ErrorCount != 0) throw new InvalidDataException(report.ToText());
            if (i >= 0) analysis.Add(new { ms, bytes });
        }

        // Separate probe of the same syntax worker on D's generated text. No attempt to
        // subtract this from full analysis, which can inspect several different documents.
        var workers = new List<object>();
        for (int i = 0; i < 10; i++)
        {
            var info = EngineLaunch.CreateStartInfo(typeof(App).Assembly.Location, ["--analyze-syntax"]);
            info.CreateNoWindow = true;
            info.UseShellExecute = false;
            info.RedirectStandardInput = info.RedirectStandardOutput = true;
            info.StandardInputEncoding = new UTF8Encoding(false);
            info.StandardOutputEncoding = Encoding.UTF8;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            long start = Stopwatch.GetTimestamp();
            using var worker = Process.Start(info) ?? throw new IOException("No syntax worker");
            try
            {
                var request = JsonSerializer.Serialize(new SyntaxCheckRequest(source));
                await worker.StandardInput.WriteLineAsync(request.AsMemory(), timeout.Token);
                await worker.StandardInput.FlushAsync(timeout.Token);
                string response = await worker.StandardOutput.ReadLineAsync(timeout.Token) ?? throw new EndOfStreamException();
                double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (JsonSerializer.Deserialize<SyntaxCheckResult>(response) is not { Error: null })
                    throw new InvalidDataException(response);
                workers.Add(new { ms, peakWorkingSet = worker.PeakWorkingSet64, cpu = worker.TotalProcessorTime.TotalMilliseconds });
                worker.StandardInput.Close();
                await worker.WaitForExitAsync(timeout.Token);
            }
            finally
            {
                if (!worker.HasExited)
                {
                    worker.Kill();
                    await worker.WaitForExitAsync();
                }
            }
        }

        // All input tasks complete synchronously. Measure just D's main scene,
        // without filesystem access, frame allocation, native code or IPC.
        var memory = new AnalysisInputTests.MemoryInput(new() { ["main.knegraph"] = text });
        Measure("D.analysis.memory", () =>
        {
            memory.Events.Clear();
            var task = Analysis.AnalysisRules.AnalyzeAsync(memory, default);
            if (!task.IsCompleted) throw new InvalidOperationException("Memory input must not switch threads.");
            return task.GetAwaiter().GetResult();
        });

        var path = Path.Combine(Directory.CreateTempSubdirectory("kne-phase2-times-").FullName, "samples.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            runtime = Environment.Version.ToString(), inputBytes = Encoding.UTF8.GetByteCount(text),
            sourceBytes = Encoding.UTF8.GetByteCount(source), result, analysis, workers
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Phase 2 measurements " + path);
    }
}
