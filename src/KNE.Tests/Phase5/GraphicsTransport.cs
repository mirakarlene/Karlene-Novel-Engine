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

    internal static async Task RunGraphicsAsync(string mode, string directory, CancellationToken token)
    {
        using var game = new CompatibilityProject("C");
        using var draft = new CompatibilityProject("C");
        var project = await game.LoadAsync();
        var copy = await draft.LoadAsync();
        Assert.NotEqual(game.Root, draft.Root);
        var original = File.ReadAllText(copy.MainScenePath);
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "KNE.Tests.csproj")))
            root = root.Parent ?? throw new DirectoryNotFoundException("KNE.Tests checkout");
        var probe = Path.GetFullPath(Path.Combine(root.FullName,
            "../tools/Kne.GraphicsPrototype/WindowProbe/bin/Release/net11.0/Kne.GraphicsPrototype.WindowProbe.dll"));
        var output = Path.Combine(directory, mode);
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { probe, "sessions", mode, directory, output }
        };

        // Native validation output bypasses Console.SetOut. Keep it off
        // the command pipe and check the log after the child has exited.
        string validation = Path.Combine(directory, mode + ".validation.txt");
        info.Environment["VK_LAYER_LOG_FILENAME"] = validation;

        // C is a verified fixture with no extensions. Do not select or start
        // either session until both native windows have passed their controls.
        var route = RoleShell<Process>.Select(PluginRole.Player, [], null, () => Process.Start(info)!);
        using var client = route.Factory;
        // Explicit ownership also covers cancellation and early client exit.
        using var requests = client.StandardInput;
        using var responses = client.StandardOutput;
        using var diagnostics = client.StandardError;
        var errors = diagnostics.ReadToEndAsync();
        Process? child = null;
        int commands = 0;
        bool workerExited = false;
        try
        {
            Assert.Equal(PluginShell.Portable, route.Shell);
            await Expect(client, "ready", errors, token);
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
            Assert.Equal(original, File.ReadAllText(copy.MainScenePath));
            if (mode != "gl")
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
            File.WriteAllText(Path.Combine(directory, mode + ".log"), await errors);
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
            commands, workerCount = child == null ? 0 : 1,
            workerExited, preview = "local", clientExited = client.HasExited
        }));
    }
}
