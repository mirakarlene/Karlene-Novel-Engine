// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using KNE.Tests.Compatibility;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace KNE.Tests.Phase4;

public sealed class LaunchTests
{
    private sealed record Role(string Id, string Build, string Owner, string[] Args, int Processes,
        string Channel, int Exit, string Effect);

    [Fact]
    public Task EditorExecutable() => RunRoles(null);

    [Fact]
    public void EditorAdmission()
    {
        using var copy = new CompatibilityProject("A");
        string path = Path.Combine(copy.Root, "settings.json");
        var trace = new ShellTrace("admission");
        // Exercise the real editor lock on an isolated profile. No changes to
        // the developer's running instance or LocalAppData settings.
        using (var first = EditorInstance.Enter(path, false))
        {
            Assert.NotNull(first);
            using var refused = EditorInstance.Enter(path, false);
            using var parallel = EditorInstance.Enter(path, true);
            trace.Record("editor", new { Refused = refused == null, Allowed = parallel != null });
        }
        using var reopened = EditorInstance.Enter(path, false);
        trace.Record("release", new { Reopened = reopened != null });
        trace.Verify();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PlaytestClosesWithEditorPipeStillOpen(bool restart)
    {
        using var copy = new CompatibilityProject("A");
        string hook = Path.Combine(copy.Root, "LaunchHook.dll");
        CompileHook(hook);
        var info = ProjectPlaytest.CreateStartInfo(copy.Root, new System.Windows.Rect(0, 0, 1280, 720));
        info.Environment["DOTNET_STARTUP_HOOKS"] = hook;
        info.Environment["KNE_ROLE_TRACE"] = copy.Root;
        // Close from the window itself, or restart then use the same editor
        // channel to close the replacement without sending EOF.
        info.Environment["KNE_ROLE_GAME"] = restart ? "restart" : "1";
        info.Environment[EngineLaunch.PluginsEnvironment] = "1";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        using var process = Process.Start(info)!;
        try
        {
            string marker = Path.Combine(copy.Root, process.Id + ".trace");
            if (restart)
            {
                while (!HasEvent(marker, "original closed"))
                {
                    Assert.False(process.HasExited);
                    await Task.Delay(50, timeout.Token);
                }
                await process.StandardInput.WriteLineAsync("close");
            }
            await process.WaitForExitAsync(timeout.Token);
            Assert.Equal(0, process.ExitCode);
            // The watchdog exits after the parent and still holds LaunchHook.dll.
            await WaitForHelpersAsync(copy.Root, marker, restart ? 4 : 3, timeout.Token);
            var events = File.ReadAllLines(marker);
            Assert.Equal(restart ? 2 : 1, events.Count(e => e == "App/GameWindow"));
            Assert.Equal(restart ? new[] { "count=True", "count=False" } : new[] { "count=True" },
                events.Where(e => e.StartsWith("count=", StringComparison.Ordinal)));
            Assert.Equal(restart ? new[] { "1", "1", "0" } : new[] { "1", "0" },
                File.ReadAllLines(marker + ".subscriptions"));
        }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
        }
    }

    [Fact]
    public void FailedEditorReleasesAdmissionBeforeRestart()
    {
        using var copy = new CompatibilityProject("A");
        string path = Path.Combine(copy.Root, "profile with spaces.json");
        using var failed = new EditorRole();
        Assert.Throws<IOException>(() => failed.TryOpen(path, false, () => throw new IOException("fixture")));

        using var restarted = new EditorRole();
        int opened = 0;
        Assert.True(restarted.TryOpen(path, false, () => opened++));
        Assert.Throws<InvalidOperationException>(() => restarted.TryOpen(path, false, () => opened++));
        using var duplicate = new EditorRole();
        Assert.False(duplicate.TryOpen(path, false, () => opened++));
        Assert.Equal(1, opened);
        restarted.Dispose();
        Assert.True(duplicate.TryOpen(path, false, () => opened++));
        Assert.Equal(2, opened);
    }

    [Fact]
    public async Task FailedWindowReleasesActiveWorkerBeforeRethrow()
    {
        using var copy = new CompatibilityProject("A");
        var project = await copy.LoadAsync();
        await using var sessions = PlayerComposition.CreateSessions();
        var owner = sessions.Create(new(project, _ => { }), default);
        await owner.RunAsync(owner.Session.StartAsync, default);
        using var child = Process.GetProcessById(Assert.IsType<int>(
            Assert.IsType<ProcessGameSession>(owner.Session).WorkerProcessId));
        Assert.False(child.HasExited);

        var failure = new IOException("fixture");
        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() =>
            GameWindow.CreateOwnedAsync(sessions, _ => throw failure).AsTask()));
        Assert.True(child.HasExited);
        Assert.Throws<ObjectDisposedException>(() => sessions.Create(new(project, _ => { }), default));
    }

    [Fact]
    public void SingleFileAndRenamedHostsKeepTheExecutableAndArguments()
    {
        Assert.Same(typeof(App).Assembly, HostBinary.Assembly);
        const string directory = @"C:\проект с пробелами\";
        string[] args = ["--engine-recovery", Path.Combine(directory, "сбой 1.json")];
        foreach (string name in new[] { "My project.exe", "dotnet.exe" })
        {
            string path = Path.Combine(directory, name);
            var info = HostBinary.PlayerStartInfo(path, directory, args);
            Assert.Equal(path, info.FileName);
            Assert.Equal(directory, info.WorkingDirectory);
            Assert.False(info.UseShellExecute);
            Assert.Equal(args, info.ArgumentList);
        }
        var single = HostBinary.ManagedStartInfo("", args);
        Assert.Equal(Environment.ProcessPath, single.FileName);
        Assert.Equal(AppContext.BaseDirectory, single.WorkingDirectory);
        Assert.Equal(args, single.ArgumentList);
    }

    [Fact]
    public void DispatchInputs()
    {
        var cases = ShellTrace.Reference("Dispatch");
        Assert.Equal(56, cases.Count);
        Assert.Equal(cases.Count, cases.Select(c => (string?)c!["Id"]).Distinct().Count());
        Assert.Equal(cases.Count, cases.Select(c => c!["Args"]!.ToJsonString()).Distinct().Count());
        foreach (var row in cases)
        {
            var args = row!["Args"]!.Deserialize<string[]>()!;
            var original = args.ToArray();
            Assert.Equal((string)row["KNE"]!, Select(args, LaunchSelection.Build.Editor));
            Assert.Equal((string)row["Game"]!, Select(args, LaunchSelection.Build.Player));
            Assert.Equal(original, args);
        }
    }

    [Fact]
    public void ExecutableInputs()
    {
        foreach (var role in JsonSerializer.Deserialize<Role[]>(ShellTrace.Read("Roles.json"))!)
        {
            // Invalid numbers still belong to the watchdog. Its handler owns parsing.
            string expected = role.Id == "invalid" ? "watchdog" : role.Id;
            if (role.Build != "Game") Assert.Equal(expected, Select(role.Args, LaunchSelection.Build.Editor));
            if (role.Build != "KNE") Assert.Equal(expected, Select(role.Args, LaunchSelection.Build.Player));
        }
    }

    private static string Select(string[] args, LaunchSelection.Build build)
    {
        // Map the production decisions to the names in the 4.0 fixtures. The
        // fourth-argument probe exercises the same worker as the scene probe.
        switch (LaunchSelection.BeforeWpf(args))
        {
            case LaunchSelection.Watchdog: return "watchdog";
            case LaunchSelection.Worker { Preview: true }: return "preview";
            case LaunchSelection.Worker { Scene: null }: return "worker";
            case LaunchSelection.Worker: return args.Length == 4 ? "fourth" : "scene";
            case null: break;
            default: throw new InvalidOperationException();
        }
        switch (LaunchSelection.WpfService(args))
        {
            case LaunchSelection.Recovery: return "recovery";
            case LaunchSelection.Syntax: return "syntax";
            case LaunchSelection.GameConsole: return "console";
            case null: break;
            default: throw new InvalidOperationException();
        }
        if (LaunchSelection.VerifyPlayer(args, build)) return "verify";
        return LaunchSelection.ForWindow(args, build) switch
        {
            LaunchSelection.Game game => game.CountSystemLaunch ? "game" : "restart",
            LaunchSelection.Playtest => "playtest",
            LaunchSelection.Editor => "editor",
            _ => throw new InvalidOperationException()
        };
    }

    [Fact]
    public void RawArgumentsStayWithTheirHandler()
    {
        const string path = @"C:\проект с пробелами\отчёт.json";
        Assert.Equal(new LaunchSelection.Watchdog("bad", "-1", path),
            LaunchSelection.BeforeWpf(["--engine-watchdog", "bad", "-1", path]));
        Assert.Equal(new LaunchSelection.Worker(path, "--preview", false),
            LaunchSelection.BeforeWpf(["--lua-worker", path, "--preview"]));
        Assert.Equal(new LaunchSelection.Worker(path, "", false),
            LaunchSelection.BeforeWpf(["--lua-worker", path, "", "--PREVIEW"]));
        Assert.Equal(new LaunchSelection.Recovery(path), LaunchSelection.WpfService(["--engine-recovery", path]));
        Assert.Equal(new LaunchSelection.GameConsole("pipe", "not a shortcut"),
            LaunchSelection.WpfService(["--game-console", "pipe", "not a shortcut"]));
        Assert.Equal(new LaunchSelection.Playtest(path, "bad area"),
            LaunchSelection.ForWindow(["--play-project", path, "bad area"], LaunchSelection.Build.Editor));
        Assert.True(LaunchSelection.DisablePlugins(["other", "--disable-plugins", "--disable-plugins"]));
        Assert.False(LaunchSelection.DisablePlugins(["--DISABLE-PLUGINS"]));
        Assert.Equal("verify", Select(["--system-restart", "--verify-player"], LaunchSelection.Build.Player));
    }

    internal static async Task RunRoles(string? executable)
    {
        string build = executable == null ? "KNE" : "Game";
        var trace = new ShellTrace("launch-" + build);
        var durations = new List<string> { "role\troot_ms\tfrom_hook_ms\tevent" };
        using var copy = new CompatibilityProject("A");
        string root = Path.Combine(copy.Root, "проект A");
        Directory.CreateDirectory(root);
        foreach (var name in new[] { "game", "engine" })
            Directory.Move(Path.Combine(copy.Root, name), Path.Combine(root, name));
        File.Move(Path.Combine(copy.Root, "project.json"), Path.Combine(root, "project.json"));
        string journal = Path.Combine(copy.Root, "report.json");
        var diagnostics = new EngineDiagnostics(journal, 123, 456, true);
        diagnostics.Report(new IOException("fixture"), "test");
        string hook = Path.Combine(copy.Root, "LaunchHook.dll");
        CompileHook(hook);
        var roles = JsonSerializer.Deserialize<Role[]>(ShellTrace.Read("Roles.json"))!;
        foreach (var role in roles.Where(r => r.Build == build || r.Build == "both"))
        {
            string path = Directory.CreateDirectory(Path.Combine(copy.Root, role.Id)).FullName;
            string[] args = role.Args.Select(arg => arg switch
            {
                "$project" => root, "$PID" => Environment.ProcessId.ToString(), "$journal" => journal, _ => arg
            }).ToArray();
            var info = executable == null ? EngineLaunch.CreateStartInfo(args) :
                new ProcessStartInfo(executable) { WorkingDirectory = Path.GetDirectoryName(executable)! };
            if (executable != null) foreach (string arg in args) info.ArgumentList.Add(arg);
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.WindowStyle = ProcessWindowStyle.Hidden;
            info.RedirectStandardInput = info.RedirectStandardOutput = info.RedirectStandardError = true;
            info.StandardInputEncoding = new UTF8Encoding(false);
            info.StandardOutputEncoding = Encoding.UTF8;
            info.Environment.Remove(RemoteDebugConnection.EnvironmentName);
            info.Environment["DOTNET_STARTUP_HOOKS"] = hook;
            info.Environment["KNE_ROLE_TRACE"] = path;
            info.Environment["KNE_ROLE_GAME"] = executable == null ? "0" : "1";
            info.Environment["KNE_WINE_COMPATIBILITY"] = "0";
            info.Environment[EngineLaunch.PluginsEnvironment] = role.Id == "playtest" ? "1" : "0";
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            var token = timeout.Token;
            long start = Stopwatch.GetTimestamp();
            using var child = Process.Start(info)!;
            long startedTicks = child.StartTime.ToUniversalTime().Ticks;
            var errors = child.StandardError.ReadToEndAsync(token);
            string marker = Path.Combine(path, child.Id + ".trace");
            try
            {
                var lines = new List<string>();
                switch (role.Channel)
                {
                    case "stdio":
                        // Sending EOF early would terminate the worker before it has replied.
                        await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new WorkerRequest(1, "start")));
                        while (await child.StandardOutput.ReadLineAsync(token) is { } line)
                        {
                            var message = JsonSerializer.Deserialize<WorkerMessage>(line)!;
                            if (message.Type is "log" or "variables") continue;
                            Assert.True(message.Type == "result", message.Error);
                            Assert.Equal(1, message.Id);
                            lines.Add(message.Snapshot!.Story.Text);
                            break;
                        }
                        Assert.Equal(role.Effect, Assert.Single(lines));
                        break;
                    case "syntax":
                        foreach (var request in new[] { "{\"Source\":\"return 'тест'\"}", "{", "{\"Source\":\"return 2\"}" })
                        {
                            await child.StandardInput.WriteLineAsync(request);
                            var result = JsonSerializer.Deserialize<SyntaxCheckResult>((await child.StandardOutput.ReadLineAsync(token))!)!;
                            lines.Add(result.Error == null ? "ok" : "bad");
                        }
                        Assert.Equal(role.Effect, string.Join(",", lines));
                        break;
                    case "stdin":
                        while (!HasEvent(marker, role.Effect))
                        {
                            Assert.False(child.HasExited, role.Id);
                            await Task.Delay(50, token);
                        }
                        foreach (string command in new[] { "performance", "clear-cache", "close" })
                            await child.StandardInput.WriteLineAsync(command);
                        break;
                    case "json":
                        using (var result = JsonDocument.Parse((await child.StandardOutput.ReadLineAsync(token))!))
                            lines.Add(result.RootElement.GetProperty("Story").GetProperty("Text").GetString()!);
                        Assert.Equal("LuaRuntime:2", Assert.Single(lines));
                        break;
                }
                child.StandardInput.Close();
                var rest = child.StandardOutput.ReadToEndAsync(token);
                await child.WaitForExitAsync(token);
                double rootMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                Assert.True(child.ExitCode == role.Exit, $"{role.Id} exit {child.ExitCode} {await errors}");
                Assert.Empty(await rest);
                Assert.Empty(await errors);
                string[] files = await WaitForHelpersAsync(path, marker, role.Processes, token);
                // Exercise EngineLaunch in both binaries, including the renamed Game host.
                var launch = File.ReadAllLines(marker + ".args");
                Assert.Equal(args, launch.Skip(5));
                foreach (string file in files)
                {
                    var helper = File.ReadAllLines(file + ".args");
                    Assert.Equal(launch.Take(5), helper.Take(5));
                    string[] command = helper[5..];
                    if (command[0] == "--engine-watchdog")
                    {
                        Assert.Equal(4, command.Length);
                        Assert.Equal(child.Id, int.Parse(command[1]));
                        Assert.Equal(startedTicks, long.Parse(command[2]));
                        Assert.True(Path.IsPathFullyQualified(command[3]));
                        Assert.StartsWith($"engine-{child.Id}-", Path.GetFileName(command[3]));
                    }
                    else
                    {
                        string project = executable == null ? root : Path.Combine(info.WorkingDirectory, "project");
                        Assert.Equal(new[] { "--lua-worker", project, Path.Combine("game", "scenes", "main.krl") }, command);
                    }
                }
                var children = files.Select(f => File.ReadAllLines(f).Where(e => e != "exit").ToArray());
                var events = File.ReadAllLines(marker);
                Assert.Equal("exit", events.Last());
                if (role.Id is "recovery" or "playtest" or "game" or "restart")
                {
                    // Recovery has no game subscriptions. Exit runs after the
                    // host has removed its handlers, before managed ProcessExit.
                    Assert.Equal(new[] { role.Id == "recovery" ? "0" : "1", "0" },
                        File.ReadAllLines(marker + ".subscriptions"));
                }
                if (Environment.GetEnvironmentVariable("KNE_PHASE4_TIMINGS") is { Length: > 0 })
                {
                    foreach (string row in File.ReadLines(marker + ".ticks"))
                    {
                        var parts = row.Split('\t');
                        double elapsed = TimeSpan.FromTicks(long.Parse(parts[0])).TotalMilliseconds;
                        durations.Add(FormattableString.Invariant($"{role.Id}\t{rootMs:F3}\t{elapsed:F3}\t{parts[1]}"));
                    }
                }
                if (role.Channel is "file" or "window") Assert.Contains(role.Effect, events);
                trace.Record(role.Id, new { role.Owner, role.Args, role.Channel, child.ExitCode, lines, events,
                    Children = children.OrderBy(c => c[0], StringComparer.Ordinal) });
            }
            finally
            {
                if (!child.HasExited) { child.Kill(entireProcessTree: true); await child.WaitForExitAsync(); }
            }
        }
        trace.Verify();
        if (Environment.GetEnvironmentVariable("KNE_PHASE4_TIMINGS") is { Length: > 0 } destination)
        {
            using var stream = new StreamWriter(new FileStream(Path.Combine(destination, build + ".tsv"), FileMode.CreateNew));
            foreach (var row in durations) stream.WriteLine(row);
        }
    }

    private static bool HasEvent(string marker, string expected)
    {
        if (!File.Exists(marker)) return false;
        // The hook opens the trace for each append. A default ReadAllLines handle
        // can deny that write and trigger recovery in a healthy child process.
        // Ignore an incomplete last event until its newline has been written.
        using var stream = File.Open(marker, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        var lines = reader.ReadToEnd().Split('\n');
        return Array.IndexOf(lines, expected, 0, lines.Length - 1) >= 0;
    }

    internal static async Task<string[]> WaitForHelpersAsync(string path, string marker, int expected, CancellationToken token)
    {
        // The player can terminate a worker before managed ProcessExit.
        // Verify OS termination instead. A PID reused after the marker
        // belongs to a different process and must never be touched.
        string[] files;
        long waitStart = Stopwatch.GetTimestamp();
        do
        {
            files = Directory.GetFiles(path, "*.trace").Where(f => f != marker).ToArray();
            if (files.Length + 1 >= expected) break;
            await Task.Delay(40, token);
        } while (Stopwatch.GetElapsedTime(waitStart).TotalSeconds < 6);
        Assert.Equal(expected, files.Length + 1);
        foreach (string file in files)
        {
            try
            {
                using var helper = Process.GetProcessById(int.Parse(Path.GetFileNameWithoutExtension(file)));
                if (!helper.HasExited && helper.StartTime.ToUniversalTime() <= File.GetCreationTimeUtc(file))
                    await helper.WaitForExitAsync(token);
            }
            catch (ArgumentException) { /* Already reaped by the OS. */ }
        }
        Assert.Equal(expected, Directory.GetFiles(path, "*.trace").Length);
        return files;
    }

    internal static void CompileHook(string path, string observer = "")
    {
        // The test assembly itself would run the test profile initializer and
        // change loaded WPF assemblies. Build a dependency-free observer instead.
        var framework = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll" or "System.Linq.dll"
                or "WindowsBase.dll" or "PresentationCore.dll" or "PresentationFramework.dll" or "System.ObjectModel.dll"
                or "System.Diagnostics.Tracing.dll" or "System.Runtime.InteropServices.dll");
        var result = CSharpCompilation.Create("LaunchHook",
            [CSharpSyntaxTree.ParseText(ShellTrace.Read("StartupHook.cs.txt")), CSharpSyntaxTree.ParseText(observer)],
            framework.Select(p => MetadataReference.CreateFromFile(p)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).Emit(path);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
    }
}
