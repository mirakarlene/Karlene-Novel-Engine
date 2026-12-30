// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KNE.Tests.Compatibility;
using Xunit;
using Protocol = KNE.WorkerProtocol<KNE.SessionCheckpoint, object, KNE.RuntimeSnapshot, object, object>;

namespace KNE.Tests.Phase8;

public sealed class NativeSlotTests
{
    // The test replaces the player side of the handshake for unpackaged
    // fixtures without extensions. Compute the revision independently so a
    // missing or changed worker-side check cannot be masked by a test flag.
    private static string OpeningRevision(CompatibilityProject copy)
    {
        var entries = new List<string>();
        foreach (var file in Directory.EnumerateFiles(copy.Root, "*", SearchOption.AllDirectories))
        {
            string name = Path.GetRelativePath(copy.Root, file).Replace('\\', '/');
            if (name is "log.txt" or "engine/build.json" ||
                name.StartsWith("saves/", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("data/", StringComparison.OrdinalIgnoreCase)) continue;

            // Streamed media contributes only its name, except the fixture tone.
            bool media = Path.GetExtension(name).ToLowerInvariant() is
                ".mp3" or ".wav" or ".wma" or ".m4a" or ".mp4" or ".wmv" or ".mov" or ".avi";
            entries.Add(media && name != "game/tone.wav" ? $"media {name}\n"
                : $"{name} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))}\n");
        }
        entries.Sort(StringComparer.Ordinal);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(entries))));
    }

    private sealed class NativeFactAttribute : FactAttribute
    {
        public NativeFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KNE_NATIVE_SLOT_PROBE")))
                Skip = "Run VerifyGame.ps1 with the native publication.";
        }
    }

    [NativeFact]
    public async Task PublishedWorkerStopsAtKrlAndGraphAndResumesAfterDetach()
    {
        foreach (bool graph in new[] { false, true })
        {
            using var copy = new CompatibilityProject("A");
            string file = graph ? "game/scenes/main.knegraph" : "game/scenes/main.krl";
            if (graph)
            {
                string config = Path.Combine(copy.Root, "project.json");
                File.WriteAllText(config, File.ReadAllText(config).Replace("main.krl", "main.knegraph"));
                File.Delete(Path.Combine(copy.Root, "game/scenes/main.krl"));
                File.WriteAllText(Path.Combine(copy.Root, file), """
                    {"Version":1,"FunctionName":"main","Nodes":[
                     {"Id":"s","Kind":"Start","Next":"speed"},
                     {"Id":"speed","Kind":"SetDialogueSpeed","Amount":0,"Next":"slots"},
                     {"Id":"slots","Kind":"SaveList","Variable":"available","Next":"text"},
                     {"Id":"text","Kind":"Dialogue","Text":"ok","Next":"end"},
                     {"Id":"end","Kind":"End","EndAction":"menu"}]}
                    """);
            }
            else File.WriteAllText(Path.Combine(copy.Root,file), "function main()\n set_text_speed(0)\n d(nil,'ok')\n kne_end('menu','')\nend");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var token = timeout.Token;
            var pauses = System.Threading.Channels.Channel.CreateUnbounded<DebugSnapshot>();
            await using var remote = new RemoteDebugConnection();
            remote.Changed += value => { if (value.Paused) pauses.Writer.TryWrite(value); };
            await remote.SetBreakpointsAsync([graph ? new(file, NodeId: "text") : new(file, 3)]);
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("KNE_NATIVE_SLOT_PROBE")!)
            {
                UseShellExecute = false, CreateNoWindow = true, ArgumentList = { "--worker", copy.Root },
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8
            };
            start.Environment[RemoteDebugConnection.EnvironmentName] = remote.PipeName;
            using var child = Process.Start(start)!;
            var errors = child.StandardError.ReadToEndAsync();
            var client = new Protocol.WorkerClient(child.StandardOutput, child.StandardInput);
            Task<Protocol.WorkerMessage> Call(int id, string command) => client.ExchangeAsync(
                new(id, command, Text: command == "prepare_opening" ? OpeningRevision(copy) : null), _ => { },
                (request, _) => request.Operation == "save_list"
                    ? Task.FromResult(SystemReply.From(new[] { "Первый", "Второй" }))
                    : throw new InvalidOperationException(request.Operation), token);
            try
            {
                var run = Task.Run(async () => { await Call(1, "prepare_opening"); return await Call(2, "start"); }, token);
                for (int i = 0; i < 8; i++)
                {
                    var paused = pauses.Reader.ReadAsync(token).AsTask();
                    if (await Task.WhenAny(paused, run) == run) throw new InvalidDataException("Missed breakpoint " + (await run).Error);
                    var snapshot = await paused;
                    var location = Assert.IsType<PreviewLocation>(snapshot.Location);
                    Assert.Equal(file, location.File);
                    if (graph ? location.NodeId == "text" : location.Line == 3)
                    {
                        Assert.True(snapshot.Variables.GetProperty("Globals").TryGetProperty("state", out _));
                        await remote.SendAsync("detach");
                        break;
                    }
                    await remote.SendAsync(i == 0 ? "step" : "continue");
                }
                Assert.Equal("ok", (await run).Snapshot!.Story.Text);
                if (graph)
                {
                    var point = (await Call(3,"checkpoint")).Checkpoint!;
                    var slots = point.Lists!.Value.GetProperty("available");
                    Assert.Equal("Первый", slots[0].GetString());
                    Assert.Equal("Второй", slots[1].GetString());
                    // The recorded result is consumed on restore, without a second live host call.
                    var restored = await client.ExchangeAsync(new(4,"restore",Checkpoint:point), _ => { },
                        (_, _) => throw new InvalidOperationException("Repeated list query"), token);
                    Assert.Equal("ok", restored.Snapshot!.Story.Text);
                }
                child.StandardInput.Close();
                await child.WaitForExitAsync(token);
                Assert.True(child.ExitCode == 0, await errors);
            }
            finally { if (!child.HasExited) child.Kill(); }
        }
    }

    private static async Task Replay(CompatibilityProject copy, Func<Func<Protocol.WorkerRequest, Task<Protocol.WorkerMessage>>, Task> route)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        using var child = Process.Start(new ProcessStartInfo(Environment.GetEnvironmentVariable("KNE_NATIVE_SLOT_PROBE")!)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            ArgumentList = { "--worker", copy.Root }
        })!;
        var errors = child.StandardError.ReadToEndAsync();
        var client = new Protocol.WorkerClient(child.StandardOutput, child.StandardInput);
        try
        {
            await route(async request =>
            {
                var response = await client.ExchangeAsync(request, _ => { },
                    (call, _) => throw new InvalidOperationException(call.Operation), limit.Token);
                Assert.True(response.Type == "result", response.Error);
                return response;
            });
        }
        finally
        {
            child.StandardInput.Close();
            try { await child.WaitForExitAsync(limit.Token); }
            finally { if (!child.HasExited) child.Kill(); }
        }
        Assert.True(child.ExitCode == 0, await errors);
    }

    [NativeFact]
    public async Task CmotionReplaysFrozenWpfCommandsAndState()
    {
        using var copy = new CompatibilityProject("C");
        string shader = Path.Combine(copy.Root, "game/negative.kneshader");
        File.WriteAllText(shader, File.ReadAllText(shader).Replace("ShaderInvert", "ShaderScanlines"));
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "KNE.slnx"))) dir = dir.Parent;
        string reference = Path.Combine(dir!.Parent!.FullName, "docs/architecture/phase-5/references/Cmotion-1280/session.json");
        var turns = JsonSerializer.Deserialize<JsonElement[]>(File.ReadAllText(reference))!;
        Assert.Equal(3, turns.Length);
        await Replay(copy, async call =>
        {
            await call(new(1, "prepare_opening", Text: OpeningRevision(copy)));
            int id = 1;
            foreach (var turn in turns)
            {
                var actual = (await call(new(++id, turn.GetProperty("command").GetString()!))).Snapshot!;
                var snapshot = turn.GetProperty("snapshot");
                var story = snapshot.GetProperty("Story");
                Assert.Equal(story.GetProperty("Kind").GetString(), actual.Story.Kind);
                Assert.Equal(story.GetProperty("Text").GetString(), actual.Story.Text);
                Assert.Equal(story.GetProperty("Speaker").GetString(), actual.Story.Speaker);
                Assert.Equal(story.GetProperty("PresentationId").GetInt64(), actual.Story.PresentationId);
                Assert.Equal(story.GetProperty("EndAction").GetString(), actual.Story.EndAction);
                Assert.True(JsonElement.DeepEquals(snapshot.GetProperty("Variables").GetProperty("Globals").GetProperty("state"), actual.Variables));
                // WPF retains the hidden scene behind the menu. The native
                // player releases it as soon as the last frame completes.
                if (actual.Story.Completed)
                {
                    Assert.Empty(actual.Visuals.Shaders);
                    Assert.Null(actual.Visuals.Background);
                    Assert.Null(actual.Visuals.Character);
                    continue;
                }
                var visuals = snapshot.GetProperty("Visuals");
                string Asset(string key) => visuals.GetProperty(key).GetString()!.Replace('\\','/').Replace("$PROJECT/", "");
                Assert.Equal(Asset("Background"), actual.Visuals.Background);
                Assert.Equal(Asset("Character"), actual.Visuals.Character);
                Assert.Equal(visuals.GetProperty("Position").GetString(), actual.Visuals.Position);
                Assert.Equal(visuals.GetProperty("Shaders").Deserialize<string[]>(), actual.Visuals.Shaders.ToArray());
            }
        });
    }

    [NativeFact]
    public async Task TranslatedTurnUsesLiveStateButReplaysAuthoredCheckpoint()
    {
        using var copy = new CompatibilityProject("C");
        File.WriteAllText(Path.Combine(copy.Root, "game/scenes/main.krl"), """
            function main()
                set_text_speed(0)
                text_input('{"variable":"friend","prompt":"Имя","auto_focus":true}')
                d('Мира', 'Привет, {friend}!')
                kne_choice('{"prompt":"Куда?","options":[{"text":"Домой"},{"text":"На улицу"}]}')
                d(nil, 'Страница')
                kne_end('menu','')
            end
            """);
        var translations = new Dictionary<string, string>
        {
            [ProjectTranslations.Key(GameTextCategory.Dialogue, "Привет, {friend}!")] = "Hello, {friend}!",
            [ProjectTranslations.Key(GameTextCategory.Interface, "Куда?")] = "Where, {friend}?",
            [ProjectTranslations.Key(GameTextCategory.Interface, "Домой")] = "Home",
            [ProjectTranslations.Key(GameTextCategory.Interface, "Имя")] = "Name",
            [ProjectTranslations.Key(GameTextCategory.Other, "Мира")] = "Mira",
            [ProjectTranslations.Key(GameTextCategory.Dialogue, "Страница")] = "Unsafe{clr}page"
        };
        var directory = Directory.CreateDirectory(Path.Combine(copy.Root, "translations"));
        File.WriteAllText(Path.Combine(directory.FullName, "en.json"), JsonSerializer.Serialize(translations));
        SessionCheckpoint? saved = null;
        static StorySnapshot Display(Protocol.WorkerMessage message) =>
            Assert.IsType<JsonElement>(message.Report).Deserialize<StorySnapshot>()!;
        await Replay(copy, async call =>
        {
            await call(new(1, "prepare_opening", Language: "en", Text: OpeningRevision(copy)));
            Assert.Equal("Name", Display(await call(new(2,"start"))).Input!.Prompt);
            var line = await call(new(3, "input", Text: "Лира"));
            Assert.Equal("Mira", Display(line).Speaker);
            Assert.Equal("Hello, Лира!", Display(line).Text);
            Assert.Equal("Hello, Лира!", Assert.Single(line.DialogueJournal!.Entries).Text);
            saved = (await call(new(4,"checkpoint"))).Checkpoint!;
            Assert.Equal("Привет, Лира!", saved.Frame.Text);
            Assert.Equal("Привет, Лира!", Assert.Single(saved.DialogueJournal!.Entries).Text);
            var choice = Display(await call(new(5,"advance")));
            Assert.Equal("Where, Лира?", choice.Text);
            Assert.Equal("Home", choice.Options[0]);
            Assert.Equal("Home", choice.ChoiceOptions!.Value[0].Text);
            var next = await call(new(6,"choose",Option: 1));
            Assert.Equal("Страница", Display(next).Text);
            Assert.Contains(next.DialogueJournal!.Entries, entry => entry.Choice && entry.Text == "Home");
        });
        await Replay(copy, async call =>
        {
            await call(new(1, "prepare_opening", Text: OpeningRevision(copy)));
            var restored = await call(new(2,"restore", Checkpoint: saved));
            Assert.Null(restored.Report);
            Assert.Equal("Привет, Лира!", restored.Snapshot!.Story.Text);
            Assert.Equal("Лира", restored.Snapshot.Variables.GetProperty("friend").GetString());
        });
    }

    [NativeFact]
    public async Task ExchangeWithPublishedWorker()
    {
        string? exe = Environment.GetEnvironmentVariable("KNE_NATIVE_SLOT_PROBE");
        using var copy = new CompatibilityProject("A");
        FullRoute.Prepare(copy);
        var project = await copy.LoadAsync();
        var directory = Path.Combine(copy.Root, "saves");
        var old = new GameSaveStore(copy.Root, directory);
        var slots = new SlotStore<SessionCheckpoint>(copy.Root, directory, SlotCodec.Portable);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        int calls = 0;
        Task<SystemReply> Invoke(SystemCall call, CancellationToken _)
        {
            calls++;
            return Task.FromResult(call.Operation == "clipboard_read" ? SystemReply.From("sample") : SystemReply.From<object?>(null));
        }
        await using var runtime = new LuaRuntime(project, _ => { }, interactive: true, pluginsEnabled: true) { SystemHost = Invoke };
        await runtime.StartAsync(token);
        var start = new ProcessStartInfo(exe!)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            ArgumentList = { "--worker", copy.Root }
        };
        using var child = Process.Start(start)!;
        var errors = child.StandardError.ReadToEndAsync(token);
        var client = new Protocol.WorkerClient(child.StandardOutput, child.StandardInput);
        long id = 0;
        Task<Protocol.WorkerMessage> Call(string command, SessionCheckpoint? point = null, int option = 0, string? text = null) =>
            client.ExchangeAsync(new(++id, command, Option: option, Checkpoint: point, Text: text), _ => { }, Invoke, token);
        try
        {
            await Call("prepare_opening", text: OpeningRevision(copy));
            await Call("start");
            foreach (var step in new[] { "advance", "choose", "choose", "input", "advance", "done" })
            {
                var before = calls;
                var native = (await Call("checkpoint")).Checkpoint!;
                var legacy = await runtime.GetCheckpointAsync(token);
                Assert.Equal(legacy.Fingerprint, native.Fingerprint);
                Assert.Equal(legacy.History, native.History.ToArray());
                await old.SaveAsync("legacy", legacy, token);
                var fromLegacy = await slots.LoadAsync("legacy", token);
                // Failed restoration must leave the previous VM alive and must
                // never repeat the write to persistent or the clipboard request.
                Assert.Equal("error", (await Call("restore", fromLegacy with { Fingerprint = "changed" })).Type);
                var restored = await Call("restore", fromLegacy);
                Assert.True(restored.Type == "result", step + " " + restored.Error + " " +
                    StorySignature.For(fromLegacy.Frame) + " vs " + StorySignature.For(native.Frame));
                Assert.Equal(legacy.Frame.Text, restored.Snapshot!.Story.Text);
                await slots.SaveAsync("native", native, token);
                await runtime.RestoreAsync(await old.LoadAsync("native", token), token);
                Assert.Equal(before, calls);
                Assert.Equal(native.Frame.Text, runtime.Story.Text);
                Assert.True(JsonElement.DeepEquals(native.State, (await runtime.CaptureCheckpointAsync(token)).State));
                if (step == "done") break;
                if (step == "advance") await runtime.AdvanceAsync(token);
                if (step == "choose") await runtime.ChooseAsync(1, token);
                if (step == "input") await runtime.SubmitInputAsync("Мира", false, token);
                var reply = await Call(step, option: step == "choose" ? 1 : 0, text: step == "input" ? "Мира" : null);
                Assert.True(reply.Type == "result", reply.Error);
            }
        }
        finally
        {
            child.StandardInput.Close();
            try { await child.WaitForExitAsync(token); }
            finally { if (!child.HasExited) child.Kill(); }
        }
        Assert.True(child.ExitCode == 0, await errors);
    }
}
