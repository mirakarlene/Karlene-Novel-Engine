// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.IO;
using KNE.Tests.Compatibility;
using KNE.Tests.Phase4;
using Xunit;

namespace KNE.Tests.Phase8;

public sealed partial class LidaraLaunchTests
{
    [GpuTheory]
    [InlineData("vulkan", false, false)]
    [InlineData("opengl", false, true)]
    [InlineData("vulkan", true, true)]
    [InlineData("opengl", true, false)]
    public async Task RestartWithEditorPipe(string api, bool interrupt, bool eof)
    {
        using var copy = new CompatibilityProject("A");
        FullRoute.PrepareRestart(copy);
        var project = await copy.LoadAsync();
        Assert.Equal("A-restart", ReviewedGame.Identify(project, default)?.Version);
        using var observer = new TempProject();
        string root = observer.ProjectPath;
        var start = Launch(copy, root, api);
        start.Environment["KNE_TEST_DELAY_WORKER"] = "restart";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var token = timeout.Token;
        using var child = Process.Start(start)!;
        try
        {
            await Notify();
            var journal = await WaitForJournalAsync(root, token);
            await Stage("ready");
            await Stage("performance");
            await Stage("clear-cache");
            child.Refresh();
            var hwnd = child.MainWindowHandle;
            Assert.True(IsWindowVisible(hwnd));
            Click(323);
            await Stage("dialogue");
            await Notify();
            await Stage("performance", 2);
            await Stage("clear-cache", 2);
            Click(340);
            await Stage("restarting");
            // Hold the new worker before its IPC handshake. The outgoing
            // worker must be gone while the editor pipe stays responsive.
            string delayed = Path.Combine(root, "delayed.pid");
            int pid;
            while (true)
            {
                await Task.Delay(30, token);
                try { if (int.TryParse(await File.ReadAllTextAsync(delayed, token), out pid)) break; }
                catch (IOException) { /* The hook is still publishing the PID. */ }
            }
            using var next = Process.GetProcessById(pid);
            int previous = int.Parse(await File.ReadAllTextAsync(Path.Combine(root, "first.pid"), token));
            try
            {
                using var old = Process.GetProcessById(previous);
                Assert.True(old.HasExited || old.StartTime > File.GetLastWriteTime(delayed));
            }
            catch (ArgumentException) { /* Already exited. */ }

            await Notify();
            if (!interrupt)
            {
                await File.WriteAllTextAsync(Path.Combine(root, "resume"), "", token);
                await Stage("restarted");
                await Stage("performance", 3);
                await Stage("clear-cache", 3);
                child.Refresh();
                Assert.Equal(hwnd, child.MainWindowHandle);
                Click(323);
                await Stage("dialogue", 2);
            }
            if (eof) child.StandardInput.Close();
            else await child.StandardInput.WriteLineAsync("close");
            await child.WaitForExitAsync(token);
            await next.WaitForExitAsync(token);
            Assert.Equal(0, child.ExitCode);
            await LaunchTests.WaitForHelpersAsync(root, Path.Combine(root, child.Id + ".trace"), interrupt ? 3 : 4, token);
            var events = EngineDiagnostics.Read(journal).Trace;
            Assert.Single(events, e => e.Detail.Contains("stage=verified "));
            Assert.Single(events, e => e.Detail.Contains("stage=ready "));
            Assert.Equal(!interrupt, events.Any(e => e.Detail.Contains("stage=restarted ")));
            Assert.Equal(interrupt ? 2 : 3, events.Count(e => e.Detail.Contains("stage=performance ")));
            Assert.Equal(interrupt ? 2 : 3, events.Count(e => e.Detail.Contains("stage=clear-cache ")));
            var locations = GameSystemServices.PersistentDirectories(copy.Root, new GameSaveStore(copy.Root).DirectoryPath);
            Assert.Equal(1, new PersistentGameStore(locations.For(project.Engine.Performance.PersistentLocation)).LaunchCount);

            async Task Notify()
            {
                await child.StandardInput.WriteLineAsync("performance");
                await child.StandardInput.WriteLineAsync("clear-cache");
            }

            void Click(int y)
            {
                Assert.True(GetClientRect(hwnd, out var rect));
                nint point = ((int)(rect.Height * (y / 720d)) << 16) | (rect.Width / 2);
                Assert.True(LidaraPumpTests.Post(hwnd, 0x200, 0, point));
                Assert.True(LidaraPumpTests.Post(hwnd, 0x201, 1, point));
                Assert.True(LidaraPumpTests.Post(hwnd, 0x202, 0, point));
            }

            async Task Stage(string name, int count = 1)
            {
                for (int i = 0; i < 250; i++)
                {
                    await Task.Delay(40, token);
                    try
                    {
                        using var file = File.Open(journal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        var state = System.Text.Json.JsonSerializer.Deserialize<EngineJournal>(file)!;
                        if (state.Trace.Count(e => e.Detail.Contains($"stage={name} ")) >= count) return;
                        if (child.HasExited || state.Failure != null) break;
                    }
                    catch (IOException) when (!child.HasExited) { }
                }
                Assert.Fail(name + ": " + string.Join(" / ", EngineDiagnostics.Read(journal).Trace.TakeLast(9).Select(e => e.Detail)));
            }
        }
        finally
        {
            if (!child.HasExited) { child.Kill(true); await child.WaitForExitAsync(); await Task.Delay(350); }
        }
    }
}
