// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_EXPORT
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Automation;
using KNE.Tests.Compatibility;
using KNE.Tests.Phase4;
using Xunit;

namespace KNE.Tests.Phase8;

public sealed partial class LidaraLaunchTests
{
    private sealed class PairSeriesAttribute : FactAttribute
    {
        public PairSeriesAttribute()
        {
            if (Environment.GetEnvironmentVariable("KNE_PAIRS") is not { Length: > 0 })
                Skip = "Set KNE_PAIRS to a fresh directory for an isolated desktop run.";
        }
    }

    // Only the child knows its managed allocation and JIT counters. Sample
    // them on demand after readiness, without polling from the UI thread.
    private const string Counters = """
        using System;
        using System.IO;
        using System.Threading;
        using System.Runtime;
        using System.Diagnostics;
        internal static class Counters
        {
            static Timer timer;
            static int sampled;
            [System.Runtime.CompilerServices.ModuleInitializer]
            internal static void Install()
            {
                string root = Environment.GetEnvironmentVariable("KNE_ROLE_TRACE");
                string path = Path.Combine(root, Environment.ProcessId + ".counters");
                timer = new Timer(_ =>
                {
                    if (!File.Exists(Path.Combine(root, "sample")) || Interlocked.Exchange(ref sampled, 1) != 0) return;
                    timer.Change(-1, -1);
                    var time = Stopwatch.GetTimestamp();
                    var jit = JitInfo.GetCompilationTime().Ticks;
                    var bytes = GC.GetTotalAllocatedBytes();
                    File.WriteAllText(path + ".tmp", string.Join(",", time, jit, bytes,
                        GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)));
                    File.Move(path + ".tmp", path);
                }, null, 100, 100);
            }
        }
        """;

    [PairSeries]
    public async Task PlayerPairs()
    {
        string root = Path.GetFullPath(Environment.GetEnvironmentVariable("KNE_PAIRS")!);
        Assert.False(Directory.Exists(root));
        Directory.CreateDirectory(root);
        using var scratch = new TempProject();
        string hook = Path.Combine(scratch.ProjectPath, "LaunchHook.dll");
        LaunchTests.CompileHook(hook, Counters);
        bool pilot = Environment.GetEnvironmentVariable("KNE_PAIR_PILOT") == "1";
        bool full = Environment.GetEnvironmentVariable("KNE_PAIR_PROJECT") == "A-full";
        string role = Environment.GetEnvironmentVariable("KNE_PAIR_ROLE") ?? "editor";
        Assert.True(role is "editor" or "export");
        using var template = new CompatibilityProject("A");
        void Prepare(CompatibilityProject copy)
        {
            if (full) FullRoute.Prepare(copy);
            else ShellSelectionTests.PrepareMinimal(copy);
        }
        Prepare(template);
        string? exe = null;
        if (role == "export")
        {
            var settings = new ProjectBuildSettings
            {
                GameId = Guid.NewGuid().ToString("N"), ReleaseMode = "framework_dependent",
                ReleasePath = Path.Combine(scratch.ProjectPath, "export"), SaveLocation = "local"
            };
            exe = (await new GameBuildExporter().BuildAsync(await template.LoadAsync(), settings, settings.ReleasePath)).Executable;
        }
        // Three independent blocks per round. Each route has a matched
        // WPF reference within each block. Reverse both order and position.
        string[] routes = ["wpf", "vulkan", "opengl", "fallback"];
        foreach (string block in new[] { "auto", "both" })
            await Run(block, 0, block);
        for (int i = 1; i <= (pilot ? 1 : 5); i++)
        {
            foreach (string series in i % 2 == 1 ? new[] { "aa", "forward", "reverse" } : ["reverse", "forward", "aa"])
            {
                foreach (string route in (series == "reverse" || series == "aa" && i % 2 == 0) ? routes.Reverse() : routes)
                    await Run(series, i, route);
                if (pilot) return;
            }
        }

        async Task Run(string series, int round, string route)
        {
            string key = $"{series}-{round}-{route}";
            string dir = Directory.CreateDirectory(Path.Combine(root, key)).FullName;
            using var observer = new TempProject();
            using var copy = new CompatibilityProject("A");
            Prepare(copy);
            ProcessStartInfo info;
            if (exe == null)
                info = ProjectPlaytest.CreateStartInfo(copy.Root, new System.Windows.Rect(0, 0, 1280, 720));
            else
            {
                string folder = Path.GetDirectoryName(exe)!;
                // Keep one binary and move only the previous trial's generated saves.
                string saves = Path.Combine(folder, "saves");
                if (Directory.Exists(saves)) Directory.Move(saves, Path.Combine(scratch.ProjectPath, key));
                info = new(exe) { UseShellExecute = false, WorkingDirectory = folder };
            }
            string temp = observer.ProjectPath;
            info.ArgumentList.Add("--player-shell=" + (route == "wpf" ? "wpf" : "lidara"));
            info.ArgumentList.Add("--player-api=" + (route is "opengl" or "vulkan" ? route : "auto"));
            info.Environment["DOTNET_STARTUP_HOOKS"] = hook;
            info.Environment["KNE_ROLE_TRACE"] = temp;
            info.Environment["SDL_WINDOW_ACTIVATE_WHEN_SHOWN"] = "0";
            info.Environment[EngineLaunch.PluginsEnvironment] = "1";
            if (route == "fallback") info.Environment["SDL_VULKAN_LIBRARY"] = Path.Combine(temp, "missing.dll");
            if (route == "both") info.Environment["SDL_VIDEO_DRIVER"] = "kne-unavailable";
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var token = deadline.Token;
            long start = Stopwatch.GetTimestamp();
            using var child = Process.Start(info)!;
            double Ms(long time) => (time - start) * 1000d / Stopwatch.Frequency;
            double Now() => Ms(Stopwatch.GetTimestamp());
            try
            {
                string journal = await WaitForJournalAsync(temp, token);
                bool wpf = route is "wpf" or "both";
                string api = route is "auto" or "vulkan" ? "Vulkan" : "OpenGL";
                EngineJournal? state = null;
                double? shown = null;
                while (true)
                {
                    try { await Task.Delay(10, token); }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        // The temporary journal is removed with this trial.
                        // Preserve the last stage, not paths or project data.
                        throw new TimeoutException($"{role}/{key}: visible={shown != null}, " +
                            $"last operation={state?.Trace.LastOrDefault()?.Operation}");
                    }
                    child.Refresh();
                    Assert.False(child.HasExited, key);
                    if (child.MainWindowHandle != 0) shown ??= Now();
                    // Both conditions are required. Polling a hidden process's
                    // journal just contends with startup writes on Windows.
                    if (shown == null) continue;
                    // The player atomically replaces the journal. Keep the
                    // handle open only for the read, never during JSON parsing.
                    byte[] data;
                    using (var stream = File.Open(journal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        data = new byte[stream.Length];
                        stream.ReadExactly(data);
                    }
                    state = JsonSerializer.Deserialize<EngineJournal>(data)!;
                    Assert.Null(state.Failure);
                    if (state.Trace.Any(e => wpf ? e.Operation == "Интерфейс готов" :
                        e.Detail.Contains($"api={api} stage=ready "))) break;
                }
                double ready = Now();
                string selected = Assert.Single(state.Trace, e => e.Detail.Contains(" result=selected ")).Detail;
                Assert.Contains(wpf ? "route=Wpf " : $"route=Lidara/{api} ", selected);
                if (route is "fallback" or "both")
                    Assert.Contains(state.Trace, e => e.Detail.Contains("route=Lidara/Vulkan reason=surface-unavailable"));
                if (route == "both")
                    Assert.Contains(state.Trace, e => e.Detail.Contains("route=Lidara/OpenGL reason=surface-unavailable"));
                var hwnd = child.MainWindowHandle;
                Assert.True(GetClientRect(hwnd, out var size));
                File.WriteAllText(Path.Combine(temp, "sample"), "");
                // Identify the three processes first, so directory IO does
                // not stretch the sampling window between host and worker.
                var ids = Directory.GetFiles(temp, "*.trace.args").Select(file =>
                {
                    int pid = int.Parse(Path.GetFileName(file).Split('.')[0]);
                    string[] args = File.ReadAllLines(file);
                    string name = pid == child.Id ? "host" : args.Contains("--lua-worker") ? "lua" :
                        args.Contains("--engine-watchdog") ? "watchdog" : throw new InvalidDataException(key);
                    return (pid, name);
                }).ToArray();
                Assert.Equal(["host", "lua", "watchdog"], ids.Select(p => p.name).Order().ToArray());
                object[] Sample() => ids.Select(p =>
                {
                    using var process = Process.GetProcessById(p.pid);
                    return new { p.pid, p.name, bytes = process.PrivateMemorySize64, working = process.WorkingSet64,
                        cpu = process.TotalProcessorTime.TotalMilliseconds, handles = process.HandleCount };
                }).ToArray();
                double begin = Now();
                var samples = Sample();
                double end = Now();
                var dedicated = GpuMemory.Read("Dedicated");
                var shared = GpuMemory.Read("Shared");
                var gpu = GpuMemory.EngineTicks();
                while (Directory.GetFiles(temp, "*.counters").Length < 3) await Task.Delay(10, token);
                var managed = Directory.GetFiles(temp, "*.counters").Select(file =>
                {
                    long[] v = File.ReadAllText(file).Split(',').Select(long.Parse).ToArray();
                    return new { pid = int.Parse(Path.GetFileNameWithoutExtension(file)), at = Ms(v[0]),
                        jit = v[1] / 10000d, allocated = v[2], gen0 = v[3], gen1 = v[4], gen2 = v[5] };
                }).ToArray();

                using var capture = await ObserveWindowAsync(hwnd, child.Id, dir, token);
                Assert.NotNull(capture);
                var control = AutomationElement.FromHandle(hwnd).FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.AutomationIdProperty, wpf ? "StartButton" : "start"));
                Assert.NotNull(control);
                Assert.True(control.Current.IsEnabled);
                var invoke = (InvokePattern)control.GetCurrentPattern(InvokePattern.Pattern);
                await Task.Delay(100, token);
                long input = Stopwatch.GetTimestamp();
                invoke.Invoke();
                double returned = Now();
                await Task.Delay(550, token);
                double dialogueBegin = Now();
                var dialogue = Sample();
                double dialogueEnd = Now();
                File.WriteAllText(Path.Combine(dir, "observer.stop"), "");
                await capture.WaitForExitAsync(token);
                Assert.Equal(0, capture.ExitCode);
                var frames = File.ReadLines(Path.Combine(dir, "display.csv")).Skip(1).Select(line => line.Split(','))
                    .Select(v => (at: long.Parse(v[0]) / 10000d - start * 1000d / Stopwatch.Frequency, hash: v[1])).ToArray();
                var menu = frames.Last(f => f.at < Ms(input));
                var changed = frames.First(f => f.at >= Ms(input) && f.hash != menu.hash);
                var last = EngineDiagnostics.Read(journal);
                if (!wpf) Assert.Contains(last.Trace, e => e.Detail.Contains($"api={api} stage=dialogue "));
                Assert.True(child.CloseMainWindow());
                await child.WaitForExitAsync(token);
                Assert.Equal(0, child.ExitCode);
                await LaunchTests.WaitForHelpersAsync(temp, Path.Combine(temp, child.Id + ".trace"), 3, token);
                string project = exe == null ? copy.Root : Path.Combine(info.WorkingDirectory, "project");
                string log = Path.Combine(project, "log.txt");
                if (File.Exists(log)) File.Copy(log, Path.Combine(dir, "log.txt"));
                long? Read(Dictionary<int,long> values) => values.TryGetValue(child.Id, out long value) ? value : null;
                var result = new { role, project = full ? "A-full" : "A-min", series, round, route, selected,
                    size.Width, size.Height, start, frequency = Stopwatch.Frequency, shown, ready, begin, end, samples, managed,
                    dialogue, dialogueBegin, dialogueEnd,
                    dedicated = Read(dedicated), shared = Read(shared), gpu = Read(gpu), input = Ms(input), returned,
                    first = frames[0].at, changed = changed.at, response = changed.at - Ms(input), closed = Now(),
                    events = state.Trace.Where(e => e.Operation is "Игровая оболочка" or "Lidara.UI").Select(e => e.Detail) };
                File.WriteAllText(Path.Combine(dir, "run.json"), JsonSerializer.Serialize(result));
            }
            finally
            {
                if (!child.HasExited) { child.Kill(true); await child.WaitForExitAsync(); }
            }
        }
    }
}
#endif
