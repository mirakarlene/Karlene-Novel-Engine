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
        var pairs = new List<object>();
        await PlayAsync(token, null, (version,a,b) =>
        {
            pairs.Add(new { version, player = a, preview = b });
            return Task.CompletedTask;
        });
        if (Environment.GetEnvironmentVariable("KNE_FRAME_CAPTURE") is { Length: >0 } directory)
        {
            using var output = new FileStream(Path.Combine(directory, "sessions.json"), FileMode.CreateNew);
            JsonSerializer.Serialize(output,pairs);
        }
    }

    // Only the transport advances the game. A GPU retry has no command
    // path back to Lua, the slot store, plugins or the persistent state.
    internal static async Task PlayAsync(CancellationToken token, Func<int,Task>? request,
        Func<int,RuntimeSnapshot,RuntimeSnapshot,Task> publish, Action<int,Process>? sample = null,
        Func<SessionCommand.Choose>? choice = null)
    {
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
        var store = new SlotStore<SessionCheckpoint>(game.Root,new GameSaveStore(game.Root).DirectoryPath,SlotCodec.Portable);
        Process? child = null;
        try { await Run(); }
        finally
        {
            if (child != null)
            {
                using (child) await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
        }

        async Task Run()
        {
            await using var workers = PlayerComposition.CreateSessions();
            await using var owner = workers.Create(new(project, _ => { }), token);
            var worker = Assert.IsType<ProcessGameSession>(owner.Session);
            var player = worker.AsRuntimeSession();
            await using var preview = sample != null ? null : new LuaRuntime(local, _ => { }, interactive: true, preview: true,
                pluginsEnabled: false).AsRuntimeSession();
            SessionCheckpoint? localSave = null;
            for (int version = 1; version <= 10; version++)
            {
                if (request != null) await request(version);
                if (version == 8)
                {
                    await player.RestoreAsync(await store.LoadAsync("play"), token);
                    if (preview != null) await preview.RestoreAsync(localSave!, token);
                }
                else
                {
                    SessionCommand command = version switch
                    {
                        1 => new SessionCommand.Start(),
                        4 => choice?.Invoke() ?? new SessionCommand.Choose(2),
                        _ => new SessionCommand.Advance()
                    };
                    await player.ExecuteAsync(command, token);
                    if (preview != null) await preview.ExecuteAsync(command, token);
                }
                child ??= Process.GetProcessById(Assert.IsType<int>(worker.WorkerProcessId));
                Assert.Equal(child.Id,worker.WorkerProcessId);
                var a = SceneCopy(player.Snapshot, game.Root);
                var b = preview == null ? a : SceneCopy(preview.Snapshot, draft.Root);
                Assert.Equal(a.Story.Text, b.Story.Text);
                Assert.Equal(a.Story.Kind, b.Story.Kind);
                Assert.Equal(a.Visuals.Background, b.Visuals.Background);
                Assert.Equal(a.Visuals.Shaders.ToArray(), b.Visuals.Shaders.ToArray());
                if (version == 7)
                {
                    var checkpoint = await player.GetCheckpointAsync(token);
                    await store.SaveAsync("play",checkpoint,token);
                    if (request != null && sample == null)
                    {
                        // Fail a staged replacement on Windows. The next
                        // publication must load the original slot, once.
                        string file = store.SlotPath("play");
                        var before = File.ReadAllBytes(file);
                        using (File.OpenRead(file))
                        {
                            var error = await Record.ExceptionAsync(() =>
                                store.SaveAsync("play",checkpoint with { Seed = checkpoint.Seed ^ 1 },token));
                            Assert.True(error is IOException or UnauthorizedAccessException,error?.ToString());
                        }
                        Assert.Equal(before,File.ReadAllBytes(file));
                        Assert.Empty(Directory.GetFiles(store.DirectoryPath,"*.tmp"));
                    }
                    if (preview != null) localSave = await preview.GetCheckpointAsync(token);
                }
                if (version == 8) Assert.Equal("Контраст", a.Story.Text);
                if (version == 10) Assert.Equal("menu", a.Story.EndAction);
                await publish(version,a,b);
                sample?.Invoke(version,child);
            }
        }
    }
}
