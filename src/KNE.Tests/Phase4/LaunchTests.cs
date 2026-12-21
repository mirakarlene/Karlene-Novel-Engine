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

    [Fact]
    public void DispatchInputs()
    {
        // Until 4.1 there is no pure selector to call. Validate the reference
        // inventory without launching a real editor on malformed arguments.
        var cases = ShellTrace.Reference("Dispatch");
        var roles = JsonSerializer.Deserialize<Role[]>(ShellTrace.Read("Roles.json"))!;
        Assert.Equal(56, cases.Count);
        Assert.Equal(cases.Count, cases.Select(c => (string?)c!["Id"]).Distinct().Count());
        Assert.Equal(cases.Count, cases.Select(c => c!["Args"]!.ToJsonString()).Distinct().Count());
        foreach (var build in new[] { "KNE", "Game" })
        {
            var names = roles.Where(r => r.Build == build || r.Build == "both").Select(r => r.Id).ToHashSet();
            if (build == "KNE") names.Add("editor");
            Assert.All(cases, c => Assert.Contains((string)c![build]!, names));
        }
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
                        while (!File.Exists(marker) || !File.ReadAllLines(marker).Contains(role.Effect))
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
                // The player can terminate a worker before managed ProcessExit.
                // Verify OS termination instead. A PID reused after the marker
                // belongs to a different process and must never be touched.
                string[] files;
                long waitStart = Stopwatch.GetTimestamp();
                do
                {
                    files = Directory.GetFiles(path, "*.trace").Where(f => f != marker).ToArray();
                    if (files.Length + 1 >= role.Processes) break;
                    await Task.Delay(40, token);
                } while (Stopwatch.GetElapsedTime(waitStart).TotalSeconds < 6);
                Assert.Equal(role.Processes, files.Length + 1);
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
                Assert.Equal(role.Processes, Directory.GetFiles(path, "*.trace").Length);
                var children = files.Select(f => File.ReadAllLines(f).Where(e => e != "exit").ToArray());
                var events = File.ReadAllLines(marker);
                Assert.Equal("exit", events.Last());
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

    private static void CompileHook(string path)
    {
        // The test assembly itself would run the test profile initializer and
        // change loaded WPF assemblies. Build a dependency-free observer instead.
        var framework = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll" or "System.Linq.dll"
                or "WindowsBase.dll" or "PresentationCore.dll" or "PresentationFramework.dll" or "System.ObjectModel.dll");
        var result = CSharpCompilation.Create("LaunchHook",
            [CSharpSyntaxTree.ParseText(ShellTrace.Read("StartupHook.cs.txt"))],
            framework.Select(p => MetadataReference.CreateFromFile(p)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).Emit(path);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
    }
}
