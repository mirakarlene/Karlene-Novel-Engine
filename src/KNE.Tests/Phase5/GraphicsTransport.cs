// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using KNE.Tests.Compatibility;
using Xunit;

namespace KNE.Tests.Phase4;

internal static partial class PresentationTransport
{
    // Native consumers use logical asset names. Reject paths outside the
    // individual fixture root before replacing it with the recording marker.
    internal static RuntimeSnapshot SceneCopy(RuntimeSnapshot source, string root)
    {
        string? Image(string? name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            var relative = Path.GetRelativePath(root, PathSafety.EnsureInside(root, name));
            return Path.Combine("$PROJECT", Path.GetRelativePath(root, ResourcePaths.Resolve(root, relative)));
        }
        var scene = source.Visuals;
        return source with { Visuals = scene with { Background = Image(scene.Background), Character = Image(scene.Character) } };
    }

    internal static async Task RunGraphicsAsync(string mode, string directory, CancellationToken token, bool full = false, bool measure = false, bool controls = false)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "KNE.Tests.csproj")))
            root = root.Parent ?? throw new DirectoryNotFoundException("KNE.Tests checkout");
        var probe = Path.GetFullPath(Path.Combine(root.FullName,
            "../tools/Kne.GraphicsPrototype/WindowProbe/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll"));
        var key = controls ? "ui-" + mode : mode;
        var output = Path.Combine(directory, key);
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { probe, controls ? "ui-session" : measure ? "budget" : full ? "live" : "sessions", mode, directory, output }
        };

        if (full) info.ArgumentList.Add(Path.GetFullPath(Path.Combine(root.FullName,
            "../../docs/architecture/phase-6/references/1280")));

        // Native validation output bypasses Console.SetOut. Keep it off
        // the command pipe and check the log after the child has exited.
        string validation = Path.Combine(directory, key + ".validation.txt");
        info.Environment["VK_LAYER_LOG_FILENAME"] = validation;

        // C is a verified fixture with no extensions. Do not select or start
        // either session until all native windows have passed their controls.
        var samples = new List<object>();
        using var supervisor = Process.GetCurrentProcess();
        void Sample(int version, Process worker)
        {
            // Read after sending the snapshot, outside command latency.
            worker.Refresh();
            supervisor.Refresh();
            samples.Add(new { version, hostWs=supervisor.WorkingSet64, hostPrivate=supervisor.PrivateMemorySize64,
                workerWs=worker.WorkingSet64, workerPrivate=worker.PrivateMemorySize64,
                hostCpuMs=supervisor.TotalProcessorTime.TotalMilliseconds, workerCpuMs=worker.TotalProcessorTime.TotalMilliseconds });
        }
        long begin = Stopwatch.GetTimestamp();
        var route = RoleShell<Process>.Select(PluginRole.Player, [], null, () => Process.Start(info)!);
        using var client = route.Factory;
        // Explicit ownership also covers cancellation and early client exit.
        using var requests = client.StandardInput;
        using var responses = client.StandardOutput;
        using var diagnostics = client.StandardError;
        var errors = diagnostics.ReadToEndAsync();
        Process? child = null;
        int commands = 0, joined = 0;
        bool workerExited = false;
        try
        {
            Assert.Equal(PluginShell.Portable, route.Shell);
            // Only a typed bootstrap failure may select WPF. Once ready,
            // a renderer failure must never start another game session.
            var status = await responses.ReadLineAsync(token);
            double readyMs = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
            if (full && status=="unavailable")
            {
                Assert.True(mode is "auto" or "reserve" or "both");
                var fallback = RoleShell<PlayerWindowFactory>.Select(PluginRole.Player,[],static ()=>new());
                Assert.Equal(PluginShell.LegacyWpf,fallback.Shell);
                Assert.NotNull(fallback.Factory);
            }
            else Assert.True(status=="ready",status ?? await errors.WaitAsync(token));
            if (controls && status=="ready")
            {
                (commands, joined) = await PlayControlsAsync(requests, responses, errors, token);
                workerExited = true;
            }
            else if (full && status=="ready")
            {
                SessionCommand.Choose? selected = null;
                async Task ReadChoice()
                {
                    var message = await responses.ReadLineAsync(token);
                    Assert.True(message != null, message == null ? await errors.WaitAsync(token) : "");
                    var fields = message!.Split(' ');
                    Assert.Equal(2, fields.Length);
                    Assert.Equal("choose", fields[0]);
                    Assert.True(int.TryParse(fields[1], out int index));
                    Assert.Equal(2, index);
                    selected = new(index);
                }
                await Phase6.FrameSessionTests.PlayAsync(token,
                    version => version == 4 ? ReadChoice() : Expect(client,version switch
                    {
                        1 => "start", 7 => "advance+save", 8 => "load", _ => "advance"
                    },errors,token),
                    async (version,player,preview) =>
                    {
                        commands++;
                        // A frozen local frame has its own unsaved source and
                        // never joins the player's advance/restore sequence.
                        var frame = !measure && version == 1 ? await LocalFrameAsync(token) : null;
                        var json = measure ? JsonSerializer.Serialize(new { version,player })
                            : JsonSerializer.Serialize(new { version,player,preview,frame });
                        await requests.WriteLineAsync(json.AsMemory(),token);
                    },measure ? Sample : null, () => selected ?? throw new InvalidDataException("Choice missing"));
                if (measure) File.WriteAllText(Path.Combine(output,"roles.json"),JsonSerializer.Serialize(new { readyMs,samples }));
                workerExited = true; // PlayAsync joins the one verified PID.
            }
            else if (!full)
            {
                using var game = new CompatibilityProject("C");
                using var draft = new CompatibilityProject("C");
                var project = await game.LoadAsync();
                var copy = await draft.LoadAsync();
                Assert.NotEqual(game.Root, draft.Root);
                var original = File.ReadAllText(copy.MainScenePath);
                await using var workers = PlayerComposition.CreateSessions();
                await using var owner = workers.Create(new(project, _ => { }), token);
                var worker = Assert.IsType<ProcessGameSession>(owner.Session);
                var player = worker.AsRuntimeSession();
                // The local path is limited to the trusted copy of C. No visual
                // client receives a project path or starts another Lua worker.
                await using var preview = new LuaRuntime(copy, _ => { }, interactive: true, preview: true,
                    pluginsEnabled: false).AsRuntimeSession();
                foreach (string request in new[] { "start", "advance", "advance" })
                {
                    await Expect(client, request, errors, token);
                    SessionCommand command = request == "start" ? new SessionCommand.Start() : new SessionCommand.Advance();
                    await player.ExecuteAsync(command, token);
                    commands++;
                    child ??= Process.GetProcessById(Assert.IsType<int>(worker.WorkerProcessId));
                    Assert.Equal(child.Id, worker.WorkerProcessId);
                    await preview.ExecuteAsync(command, token);
                    var pair = new { player = SceneCopy(player.Snapshot, game.Root), preview = SceneCopy(preview.Snapshot, draft.Root) };
                    await requests.WriteLineAsync(JsonSerializer.Serialize(pair).AsMemory(), token);
                }
                Assert.Equal(original, File.ReadAllText(copy.MainScenePath));
            }
            await Expect(client, "done", errors, token);
            requests.Close();
            await client.WaitForExitAsync(token);
            Assert.True(client.ExitCode == 0, await errors);
            // The layer prints one buffered notice per instance on exit.
            // No other trailing text (especially a command) is acceptable.
            while (await responses.ReadLineAsync(token) is { } line)
            {
                Assert.NotEqual("gl", mode);
                Assert.StartsWith("Validation Layer Info - Logging validation error", line);
                Assert.Contains(Path.GetFileName(validation), line);
            }
            if (!measure && mode != "gl")
            {
                string log = File.ReadAllText(validation);
                Assert.Contains("Synchronization", log);
                Assert.DoesNotMatch("Validation (Error|Warning|Performance)|VUID-|SYNC-HAZARD", log);
            }
        }
        finally
        {
            if (!client.HasExited) client.Kill(entireProcessTree: true);
            await client.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            File.WriteAllText(Path.Combine(directory, key + ".log"), await errors);
            if (child != null)
            {
                using (child)
                {
                    await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                    workerExited = child.HasExited;
                }
            }
        }
        File.WriteAllText(Path.Combine(output, "transport.json"), JsonSerializer.Serialize(new
        {
            commands, workerCount = workerExited ? (controls ? joined : 1) : 0,
            workerExited, preview = !measure && workerExited ? "local" : null, clientExited = client.HasExited
        }));
    }

    internal static async Task<RuntimeSnapshot> LocalFrameAsync(CancellationToken token)
    {
        using var draft = new CompatibilityProject("D");
        var project = await draft.LoadAsync();
        string original = File.ReadAllText(project.MainScenePath);
        var graph = VisualScript.Parse(original.Replace("\"Строка 101\"","\"Черновик 101\""));
        var source = new EditorPreviewSource(project.MainScenePath,graph.Compile(editorPreview:true),StepCommands:false);
        await using var frame = new LuaRuntime(project,_=>{},interactive:true,preview:true,
            editorSource:source,pluginsEnabled:false).AsRuntimeSession();
        await frame.ExecuteAsync(new SessionCommand.Start(),token);
        await frame.ExecuteAsync(new SessionCommand.Choose(2),token);
        var result = SceneCopy(frame.Snapshot,draft.Root);
        Assert.Equal("Черновик 101",result.Story.Text);
        Assert.Equal("line101",result.Story.Identity?.BlockId);
        Assert.Equal(original,File.ReadAllText(project.MainScenePath));
        return result;
    }
}
