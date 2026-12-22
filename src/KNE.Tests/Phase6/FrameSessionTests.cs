// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using KNE.Tests.Compatibility;
using static KNE.Tests.Phase4.PresentationTransport;
using Xunit;

namespace KNE.Tests.Phase6;

// Reuse the transport's project-root remapping. Neither KNE nor its test
// host needs a reference to the experimental rendering assemblies.
public sealed class FrameSessionTests
{
    [Fact]
    public async Task PlayerAndPreviewPublishFullControlWithoutWindow()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        CancellationToken token = timeout.Token;
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "KNE.Tests.csproj")))
            root = root.Parent ?? throw new DirectoryNotFoundException("KNE.Tests checkout");
        string source = Path.Combine(root.FullName, "../../docs/architecture/phase-6/references/1280");
        var files = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(source, "scene.json")))
            .GetProperty("files").EnumerateArray().ToDictionary(p => p.GetProperty("Key").GetString()!,
                p => p.GetProperty("Value").GetString());
        async Task<ProjectInfo> Prepare(CompatibilityProject copy)
        {
            foreach (string relative in new[] { "game/scenes/main.krl", "game/night.png", "game/lines.kneshader",
                "game/strong.kneshader", "engine/scene-performance.json" })
                File.Copy(Path.Combine(source, Path.GetFileName(relative)), Path.Combine(copy.Root, relative), true);
            foreach (var path in Directory.EnumerateFiles(copy.Root, "*", SearchOption.AllDirectories))
                Assert.Equal(files[Path.GetRelativePath(copy.Root,path).Replace('\\','/')],
                    Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))));
            return await copy.LoadAsync();
        }

        using var game = new CompatibilityProject("C");
        using var draft = new CompatibilityProject("C");
        var project = await Prepare(game);
        var local = await Prepare(draft);
        var pairs = new List<object>();
        using var child = await Run();
        await child.WaitForExitAsync(token);

        if (Environment.GetEnvironmentVariable("KNE_FRAME_CAPTURE") is { Length: >0 } directory)
        {
            using var output = new FileStream(Path.Combine(directory, "sessions.json"), FileMode.CreateNew);
            JsonSerializer.Serialize(output, pairs);
        }

        async Task<Process> Run()
        {
            await using var workers = PlayerComposition.CreateSessions();
            await using var owner = workers.Create(new(project, _ => { }), token);
            var worker = Assert.IsType<ProcessGameSession>(owner.Session);
            var player = worker.AsRuntimeSession();
            await using var preview = new LuaRuntime(local, _ => { }, interactive: true, preview: true,
                pluginsEnabled: false).AsRuntimeSession();
            SessionCheckpoint? saved = null, localSave = null;
            int? pid = null;
            for (int version = 1; version <= 10; version++)
            {
                if (version == 8)
                {
                    await player.RestoreAsync(saved!, token);
                    await preview.RestoreAsync(localSave!, token);
                }
                else
                {
                    SessionCommand command = version switch
                    {
                        1 => new SessionCommand.Start(),
                        4 => new SessionCommand.Choose(2),
                        _ => new SessionCommand.Advance()
                    };
                    await player.ExecuteAsync(command, token);
                    await preview.ExecuteAsync(command, token);
                }
                pid ??= Assert.IsType<int>(worker.WorkerProcessId);
                Assert.Equal(pid, worker.WorkerProcessId);
                var a = SceneCopy(player.Snapshot, game.Root);
                var b = SceneCopy(preview.Snapshot, draft.Root);
                Assert.Equal(a.Story.Text, b.Story.Text);
                Assert.Equal(a.Story.Kind, b.Story.Kind);
                Assert.Equal(a.Visuals.Background, b.Visuals.Background);
                Assert.Equal(a.Visuals.Shaders.ToArray(), b.Visuals.Shaders.ToArray());
                if (version == 7)
                {
                    saved = await player.GetCheckpointAsync(token);
                    localSave = await preview.GetCheckpointAsync(token);
                }
                if (version == 8) Assert.Equal("Контраст", a.Story.Text);
                if (version == 10) Assert.Equal("menu", a.Story.EndAction);
                pairs.Add(new { version, player = a, preview = b });
            }
            return Process.GetProcessById(pid!.Value);
        }
    }
}
