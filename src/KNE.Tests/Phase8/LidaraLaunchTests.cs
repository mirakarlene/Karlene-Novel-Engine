// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using KNE.Tests.Compatibility;
using KNE.Tests.Phase4;
using Xunit;
using Xunit.Abstractions;

namespace KNE.Tests.Phase8;

public sealed partial class LidaraLaunchTests(ITestOutputHelper output)
{
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint window, out Bounds bounds);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out Bounds bounds);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { public int Left, Top, Width, Height; }

    [GpuTheory]
    [InlineData("vulkan")]
    [InlineData("opengl")]
    public async Task RequiredApiCannotBecomeWpf(string api)
    {
        using var copy = new CompatibilityProject("A");
        ShellSelectionTests.PrepareMinimal(copy);
        using var observer = new TempProject();
        string root = observer.ProjectPath;
        var start = Launch(copy, root, api);
        start.Environment["SDL_VIDEO_DRIVER"] = "kne-unavailable";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        using var child = Process.Start(start)!;
        string marker = Path.Combine(root, child.Id + ".trace");
        try
        {
            await child.WaitForExitAsync(timeout.Token);
            Assert.Equal(1, child.ExitCode);
            Assert.Contains("App/KneMessageBox", File.ReadAllLines(marker));
            var watchdog = Assert.Single(await LaunchTests.WaitForHelpersAsync(root, marker, 2, timeout.Token));
            var journal = EngineDiagnostics.Read(File.ReadAllLines(watchdog + ".args")[^1]);
            Assert.Contains(journal.Trace, e => e.Detail.Contains("reason=surface-unavailable result=failed/PlayerShellException"));
            Assert.DoesNotContain(journal.Trace, e => e.Detail.Contains("route=Wpf"));
            Assert.False(File.Exists(Path.Combine(copy.Root, "log.txt")));
        }
        finally
        {
            if (!child.HasExited) { child.Kill(true); await child.WaitForExitAsync(); await Task.Delay(350); }
        }
    }

    [GpuTheory]
    [InlineData("wpf")]
    public async Task ExplicitWpfDoesNotProbeSdl(string shell)
    {
        using var copy = new CompatibilityProject("A");
        ShellSelectionTests.PrepareMinimal(copy);
        using var observer = new TempProject();
        string root = observer.ProjectPath;
        var start = Launch(copy, root, "vulkan", shell);
        start.Environment["KNE_ROLE_GAME"] = "1";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        using var child = Process.Start(start)!;
        string marker = Path.Combine(root, child.Id + ".trace");
        try
        {
            await child.WaitForExitAsync(timeout.Token);
            Assert.Equal(0, child.ExitCode);
            var helpers = await LaunchTests.WaitForHelpersAsync(root, marker, 3, timeout.Token);
            var args = helpers.Select(h => File.ReadAllLines(h + ".args")).ToArray();
            Assert.Single(args, a => a.Contains("--lua-worker"));
            Assert.Single(File.ReadAllLines(marker), line => line == "App/GameWindow");
            string journal = Assert.Single(args, a => a.Contains("--engine-watchdog"))[^1];
            var entries = EngineDiagnostics.Read(journal).Trace;
            Assert.Contains(entries, e => e.Detail.Contains("route=Wpf reason=forced-wpf result=selected"));
            Assert.DoesNotContain(entries, e => e.Operation == "Lidara.UI");
        }
        finally
        {
            if (!child.HasExited) { child.Kill(true); await child.WaitForExitAsync(); await Task.Delay(350); }
        }
    }

    [GpuTheory]
    [InlineData("vulkan", false, "Vulkan")]
    [InlineData("opengl", false, "OpenGL")]
    [InlineData("auto", false, "Vulkan")]
    [InlineData("auto", true, "OpenGL")]
    public async Task Minimal(string api, bool blockVulkan, string expected)
    {
        using var copy = new CompatibilityProject("A");
        ShellSelectionTests.PrepareMinimal(copy);
        using var observer = new TempProject();
        string root = observer.ProjectPath;
        var start = Launch(copy, root, api);
        if (blockVulkan) start.Environment["SDL_VULKAN_LIBRARY"] = Path.Combine(root,"missing.dll");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var token = timeout.Token;
        long processStart = Stopwatch.GetTimestamp();
        var clock = Stopwatch.StartNew();
        using var child = Process.Start(start)!;
        string marker = Path.Combine(root, child.Id + ".trace");
        string? journal = null;
        try
        {
            journal = await WaitForJournalAsync(root, token);
            await Stage("ready");
            child.Refresh();
            var hwnd = child.MainWindowHandle;
            Assert.True(IsWindowVisible(hwnd));
            output.WriteLine($"visible {clock.ElapsedMilliseconds} ms");
            using var observerProcess = await ObserveWindowAsync(hwnd, child.Id, root, token);
            long firstClick = 0;
            for (int pass = 1; pass <= 2; pass++)
            {
                if (pass == 2)
                {
                    // The preceding playthrough has returned to the menu.
                    // Its VM must already be gone before the second Start.
                    string previous = Assert.Single(Directory.GetFiles(root, "*.trace.args"),
                        path => File.ReadAllLines(path).Contains("--lua-worker"));
                    int pid = int.Parse(Path.GetFileName(previous).Split('.')[0]);
                    try
                    {
                        using var previousWorker = Process.GetProcessById(pid);
                        Assert.True(previousWorker.HasExited || previousWorker.StartTime > File.GetLastWriteTime(previous));
                    }
                    catch (ArgumentException) { /* Process already exited. */ }
                    Assert.True(GetClientRect(hwnd, out var client));
                    Assert.True(GetWindowRect(hwnd, out var outer));
                    Assert.True(SetWindowPos(hwnd, 0, 0, 0, 960 + outer.Width - outer.Left - client.Width,
                        540 + outer.Height - outer.Top - client.Height, 0x16));
                    await Task.Delay(150, token);
                    Assert.True(GetClientRect(hwnd, out client));
                    Assert.Equal((960, 540), (client.Width, client.Height));
                    Click(439); // Disabled settings must leave the same menu active.
                    await Task.Delay(100, token);
                }
                if (pass == 1) firstClick = Stopwatch.GetTimestamp();
                Click(323);
                await Stage("dialogue", pass);
                if (pass == 1 && observerProcess != null)
                {
                    await Task.Delay(250, token);
                    await File.WriteAllTextAsync(Path.Combine(root, "observer.stop"), "", token);
                    await observerProcess.WaitForExitAsync(token);
                    Assert.Equal(0, observerProcess.ExitCode);
                    // WGC timestamps use the system QPC epoch in 100 ns units.
                    // Compare the same eight pixels outside the menu panel, with no cursor.
                    var samples = File.ReadLines(Path.Combine(root, "display.csv")).Skip(1)
                        .Select(line => line.Split(',')).Select(p => (Time: long.Parse(p[0]), Hash: p[1])).ToArray();
                    static long Ticks(long qpc) => (long)(qpc * (10000000d / Stopwatch.Frequency));
                    var before = samples.Last(s => s.Time < Ticks(firstClick));
                    var changed = samples.First(s => s.Time >= Ticks(firstClick) && s.Hash != before.Hash);
                    output.WriteLine($"WGC {expected} total={(changed.Time-Ticks(processStart))/10000d:F2} ms " +
                        $"input={(changed.Time-Ticks(firstClick))/10000d:F2} ms");
                }
                Click(350);
                await Stage("choice", pass);
                Click(pass == 1 ? 540 : 590);
                await Stage("menu", pass + 1);
            }
            Click(555);
            await child.WaitForExitAsync(token);
            Assert.Equal(0, child.ExitCode);
            var helpers = await LaunchTests.WaitForHelpersAsync(root, marker, 4, token);
            Assert.Equal(2, helpers.Count(path => File.ReadAllLines(path + ".args").Contains("--lua-worker")));
            Assert.DoesNotContain("App/GameWindow", File.ReadAllLines(marker));
            var entries = EngineDiagnostics.Read(journal).Trace;
            if (blockVulkan)
                Assert.Contains(entries, e => e.Detail.Contains("route=Lidara/Vulkan reason=surface-unavailable"));
            Assert.Contains(entries, e => e.Detail.Contains($"route=Lidara/{expected} reason=reviewed result=selected"));
            Assert.Contains(entries, e => e.Detail.Contains("stage=selected-1 "));
            Assert.Contains(entries, e => e.Detail.Contains("stage=selected-2 "));

            void Click(int y)
            {
                Assert.True(GetClientRect(hwnd, out var rect));
                double scale = Math.Min(rect.Width / 1280d, rect.Height / 720d);
                int py = (int)Math.Round(rect.Height / 2d + (y - 360) * scale);
                nint point = (py << 16) | (rect.Width / 2);
                Assert.True(LidaraPumpTests.Post(hwnd, 0x200, 0, point));
                Assert.True(LidaraPumpTests.Post(hwnd, 0x201, 1, point));
                Assert.True(LidaraPumpTests.Post(hwnd, 0x202, 0, point));
            }

            async Task Stage(string name, int count = 1)
            {
                long start = clock.ElapsedMilliseconds;
                while (true)
                {
                    // The running process atomically replaces its journal.
                    // A reader without delete sharing can block publication.
                    EngineJournal state;
                    try
                    {
                        using var file = File.Open(journal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        state = System.Text.Json.JsonSerializer.Deserialize<EngineJournal>(file)!;
                    }
                    catch (IOException) when (!child.HasExited && !token.IsCancellationRequested)
                    {
                        await Task.Delay(20, token);
                        continue;
                    }
                    if (state.Trace.Count(e => e.Detail.Contains($"stage={name} ")) == count)
                    {
                        output.WriteLine($"{name} {clock.ElapsedMilliseconds} ms");
                        return;
                    }
                    if (child.HasExited || state.Failure != null || clock.ElapsedMilliseconds - start > 10000)
                        throw new InvalidOperationException(name + ": " + state.Failure + " " +
                            string.Join(" / ",state.Trace.Select(e => e.Detail)));
                    await Task.Delay(20, token);
                }
            }
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
                await child.WaitForExitAsync();
                await Task.Delay(350);
            }
        }
    }

    [GpuTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SlowOpening(bool closeEarly)
    {
        using var copy = new CompatibilityProject("A");
        ShellSelectionTests.PrepareMinimal(copy);
        using var observer = new TempProject();
        string root = observer.ProjectPath;
        var start = Launch(copy, root, "opengl");
        start.Environment["KNE_TEST_DELAY_WORKER"] = "1";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        using var child = Process.Start(start)!;
        string marker = Path.Combine(root, child.Id + ".trace");
        try
        {
            do
            {
                await Task.Delay(30, timeout.Token);
                child.Refresh();
            } while (child.MainWindowHandle == 0);
            Assert.True(IsWindowVisible(child.MainWindowHandle));
            // The delayed module initializer runs before the standard hook
            // can write its .trace. Keep a handle to the actual worker.
            int workerId = int.Parse(await File.ReadAllTextAsync(Path.Combine(root, "delayed.pid"), timeout.Token));
            using var worker = Process.GetProcessById(workerId);
            if (closeEarly) Assert.True(LidaraPumpTests.Post(child.MainWindowHandle, 0x10, 0, 0));
            else
            {
                await File.WriteAllTextAsync(Path.Combine(root, "resume"), "", timeout.Token);
                while (true)
                {
                    await Task.Delay(50, timeout.Token);
                    using var log = File.Open(Path.Combine(copy.Root, "log.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var reader = new StreamReader(log);
                    if (reader.ReadToEnd().Contains("Готово")) break;
                }
                await child.StandardInput.WriteLineAsync("close");
            }
            await child.WaitForExitAsync(timeout.Token);
            await worker.WaitForExitAsync(timeout.Token);
            Assert.Equal(0, child.ExitCode);
            var helpers = await LaunchTests.WaitForHelpersAsync(root, marker, closeEarly ? 2 : 3, timeout.Token);
            var args = helpers.Select(h => File.ReadAllLines(h + ".args")).ToArray();
            string journal = Assert.Single(args, a => a.Contains("--engine-watchdog"))[^1];
            var entries = EngineDiagnostics.Read(journal).Trace;
            Assert.Contains(entries, e => e.Detail.Contains("stage=loading "));
            Assert.Single(entries, e => e.Detail.Contains("stage=hidden-menu "));
            Assert.Equal(closeEarly ? 0 : 1, entries.Count(e => e.Detail.Contains("stage=menu ")));
            Assert.Equal(!closeEarly, entries.Any(e => e.Detail.Contains("stage=ready ")));
            Assert.DoesNotContain("App/GameWindow", File.ReadAllLines(marker));
        }
        finally
        {
            if (!child.HasExited) { child.Kill(true); await child.WaitForExitAsync(); await Task.Delay(350); }
        }
    }

    private static async Task<Process?> ObserveWindowAsync(nint hwnd, int pid, string root, CancellationToken token,
        bool dialogue = false)
    {
        if (Environment.GetEnvironmentVariable("KNE_PLAYTEST_OBSERVER") is not { Length: > 0 } path) return null;
        var info = new ProcessStartInfo(path)
        {
            ArgumentList = { hwnd.ToString(), pid.ToString(), root },
            UseShellExecute = false, CreateNoWindow = true
        };
        if (dialogue) info.ArgumentList.Add("--dialogue");
        var observer = Process.Start(info)!;
        while (!File.Exists(Path.Combine(root, "observer.ready")))
        {
            Assert.False(observer.HasExited);
            await Task.Delay(20, token);
        }
        await Task.Delay(250, token);
        return observer;
    }

    private static async Task<string> WaitForJournalAsync(string root, CancellationToken token)
    {
        // A filename can appear before the hook closes its exclusive writer.
        // Never start observing an incomplete argument vector.
        while (true)
        {
            await Task.Delay(35, token);
            try
            {
                var args = Directory.GetFiles(root, "*.trace.args").Select(File.ReadAllLines)
                    .FirstOrDefault(a => a.Contains("--engine-watchdog"));
                if (args != null && File.Exists(args[^1])) return args[^1];
            }
            catch (IOException) { /* The hook is still publishing the arguments. */ }
        }
    }

    private static ProcessStartInfo Launch(CompatibilityProject copy, string root, string api, string shell = "lidara")
    {
        var start = ProjectPlaytest.CreateStartInfo(copy.Root, new System.Windows.Rect(0, 0, 1280, 720));
        start.ArgumentList.Add("--player-shell=" + shell);
        start.ArgumentList.Add("--player-api=" + api);
        string hook = Path.Combine(root, "LaunchHook.dll");
        // The failure dialog is not a taskbar window. Dismiss only the
        // expected diagnostic in this test's own playtest process.
        LaunchTests.CompileHook(hook, """
            using System;
            using System.Windows;
            internal static class ErrorObserver
            {
                [System.Runtime.CompilerServices.ModuleInitializer]
                internal static void Install()
                {
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "--lua-worker") >= 0 &&
                        Environment.GetEnvironmentVariable("KNE_TEST_DELAY_WORKER") is "1" or "restart")
                    {
                        var root = Environment.GetEnvironmentVariable("KNE_ROLE_TRACE");
                        var first = System.IO.Path.Combine(root, "first.pid");
                        if (Environment.GetEnvironmentVariable("KNE_TEST_DELAY_WORKER") == "restart" && !System.IO.File.Exists(first))
                        {
                            System.IO.File.WriteAllText(first, Environment.ProcessId.ToString());
                            return;
                        }
                        System.IO.File.WriteAllText(System.IO.Path.Combine(root, "delayed.pid"), Environment.ProcessId.ToString());
                        for (int i = 0; i < 500 && !System.IO.File.Exists(System.IO.Path.Combine(root, "resume")); i++)
                            System.Threading.Thread.Sleep(20);
                    }
                    if (Array.IndexOf(Environment.GetCommandLineArgs(), "--play-project") >= 0)
                    {
                        Watch();
                        if (Environment.GetEnvironmentVariable("KNE_TEST_INPUT") == "1")
                        {
                            // *.trace is reserved for the process lifetime probes.
                            var path = System.IO.Path.Combine(Environment.GetEnvironmentVariable("KNE_ROLE_TRACE"), "input.csv");
                            AppContext.SetData("KNE.ProbeInput", (Action<string>)(row =>
                                System.IO.File.AppendAllText(path, row + Environment.NewLine)));
                        }
                    }
                }

                private static void Watch() =>
                    EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
                        new RoutedEventHandler((sender, args) =>
                        {
                            if (sender == args.OriginalSource && sender is Window window &&
                                window.GetType().Name == "KneMessageBox" && window.Title == "Игровая оболочка недоступна")
                                window.Dispatcher.BeginInvoke(new Action(window.Close));
                        }));
            }
            """);
        start.Environment["DOTNET_STARTUP_HOOKS"] = hook;
        start.Environment["KNE_ROLE_TRACE"] = root;
        start.Environment["SDL_WINDOW_ACTIVATE_WHEN_SHOWN"] = "0";
        start.Environment[EngineLaunch.PluginsEnvironment] = "1";
        return start;
    }
}
