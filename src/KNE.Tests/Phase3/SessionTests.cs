// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using KNE.Tests.Compatibility;
using Xunit;
using Xunit.Sdk;

namespace KNE.Tests.Phase3;

public sealed class SessionTests
{
    internal static string[] Actions(string route) =>
        JsonSerializer.Deserialize<Dictionary<string, string[]>>(
            File.ReadAllText(Path.Combine(SessionTrace.DirectoryPath, "Routes.json")))![route];

    internal static async Task<GameCheckpoint> Initial(ProjectInfo project)
    {
        // A worker with an editor draft intentionally omits checkpoints. Use the
        // seedable local entry point once, then restore into an ordinary worker.
        var source = new EditorPreviewSource(project.MainScenePath, File.ReadAllText(project.MainScenePath),
            StepCommands: false, Seed: 1729);
        await using var lua = new LuaRuntime(project, _ => { }, interactive: true, editorSource: source);
        await lua.StartAsync();
        var initial = await lua.CaptureCheckpointAsync();
        Assert.Equal(842, initial.State.GetProperty("roll").GetInt32());
        return initial;
    }

    [Theory]
    [InlineData("A")]
    [InlineData("B")]
    [InlineData("C")]
    [InlineData("D")]
    [InlineData("E")]
    [InlineData("E-disabled")]
    public async Task RecordedWorker(string route)
    {
        using var copy = new CompatibilityProject(route[..1]);
        var project = await copy.LoadAsync();
        var trace = new SessionTrace(route, copy.Root);
        var store = new GameSaveStore(copy.Root);
        var services = new GameSystemServices(project, store);
        var history = new GameRollbackHistory(4);
        var initial = route == "B" ? await Initial(project) : null;
        GameCheckpoint? saved = null;
        DialogueJournalSnapshot? journal = null;
        WireSession? wire = null;
        string original = File.ReadAllText(project.MainScenePath);

        try
        {
            foreach (var action in Actions(route))
            {
                if (action == "close")
                {
                    await wire!.DisposeAsync();
                    wire = null;
                    journal = null;
                    trace.NewWorker();
                    trace.Record(action, null);
                    continue;
                }
                if (action == "save")
                {
                    await store.SaveAsync("recorded", history.Attach(saved!));
                    trace.Record(action, JsonNode.Parse(await File.ReadAllTextAsync(store.SlotPath("recorded"))));
                    continue;
                }

                wire ??= new WireSession(project, route != "E-disabled", route == "D");
                var parts = action.Split(' ', 2);
                var command = parts[0];
                WorkerRequest request = new(0, command);
                switch (command)
                {
                    case "initial": request = new(0, "restore", Checkpoint: initial); break;
                    case "tick": request = new(0, command, Seconds: double.Parse(parts[1], CultureInfo.InvariantCulture)); break;
                    case "choose": request = new(0, command, int.Parse(parts[1], CultureInfo.InvariantCulture)); break;
                    case "input": request = new(0, command, Text: parts[1]); break;
                    case "load":
                        saved = await store.LoadAsync("recorded");
                        history.Restore(saved);
                        request = new(0, "restore", Checkpoint: saved);
                        break;
                    case "rollback":
                        request = new(0, "restore", Checkpoint: history.Peek());
                        break;
                    case "plugin_event_input":
                    case "plugin_input":
                        request = new(0, command, Text: JsonSerializer.Serialize(new PluginInput("key", "Space")));
                        break;
                    case "start_preview":
                    case "seek_preview":
                        var path = Path.GetRelativePath(copy.Root, project.MainScenePath).Replace('\\', '/');
                        var draft = command == "start_preview"
                            ? new EditorPreviewSource(path, VisualScript.Parse(original.Replace("Середина", "Черновик")).Compile(editorPreview: true), Seed: 1729)
                            : null;
                        request = new(0, command, Text: JsonSerializer.Serialize(new PreviewSeek(path, 0, parts[1], null)),
                            EditorSource: draft);
                        break;
                }

                var exchange = await wire.Send(request, services);
                var message = exchange.Result;
                trace.Record(action, exchange.Lines);
                journal = message.DialogueJournal ?? journal;
                if (command == "capture") history.Push(message.Checkpoint!);
                if (command == "checkpoint") saved = message.Checkpoint! with { DialogueJournal = journal };
                if (command == "rollback") history.Pop();
                if (command == "start_preview") Assert.Contains("Черновик", message.Snapshot!.Story.Options);
                if (command == "seek_preview") Assert.Equal(parts[1], message.Snapshot!.Location?.NodeId);
                if (route == "B")
                    trace.Record("persistent", JsonSerializer.SerializeToNode(new PersistentGameStore(store.DirectoryPath).Get("last")));
            }
        }
        finally
        {
            if (wire != null) await wire.DisposeAsync();
        }
        Assert.Equal(original, File.ReadAllText(project.MainScenePath));
        trace.Verify();
    }

    [Fact]
    public async Task EmptyAnswerLimitIsExplicit()
    {
        using var copy = new CompatibilityProject("B");
        var store = new GameSaveStore(copy.Root);
        var initial = await Initial(await copy.LoadAsync());
        Assert.Equal("", initial.Frame.Options[0]);
        await store.SaveAsync("empty", initial);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync("empty"));
        var history = new GameRollbackHistory(4);
        history.Push(initial);
        var valid = initial with { Frame = initial.Frame with { Options = ["One", "Two"] } };
        GameRollbackHistory.Validate(valid);
        Assert.Throws<InvalidDataException>(() => GameRollbackHistory.Validate(history.Attach(valid)));
    }

    [Theory]
    [InlineData("choose 1", "Option", "2")]
    [InlineData("tick 1.75", "RemainingSeconds", "0.251")]
    [InlineData("checkpoint", "ExpectedFrame", "\"other\"")]
    [InlineData("checkpoint", "roll", "841")]
    [InlineData("input Мира", "Arguments", "[\"last\",\"Аня\"]")]
    [InlineData("input Мира", "Arguments", "swap")]
    public void MismatchIncludesFirstChangedField(string action, string key, string replacement)
    {
        var route = JsonNode.Parse(File.ReadAllText(Path.Combine(SessionTrace.DirectoryPath, "Baseline", "B.json")))!.AsArray();
        var original = route.Single(row => row!["Action"]!.GetValue<string>() == action)!;
        var replay = route.DeepClone().AsArray();
        var changed = replay[route.IndexOf(original)]!;
        var lines = changed["Observation"]!.AsArray();
        var target = key switch
        {
            "Option" => lines[0],
            "RemainingSeconds" => lines.Last()!["Snapshot"]!["Story"]!["ChoiceTimer"],
            "ExpectedFrame" => lines.Last()!["Checkpoint"]!["History"]![0],
            "roll" => lines.Last()!["Checkpoint"]!["State"],
            "Arguments" => lines[1]!["SystemCall"],
            _ => throw new InvalidDataException(key)
        };
        Assert.True(target!.AsObject().ContainsKey(key));
        if (replacement == "swap")
        {
            // Exchange the first two real system calls. The first changed turn
            // must point at the first persistent_set, before the next answer.
            var next = replay.Single(row => row!["Action"]!.GetValue<string>() == "input Ира")!;
            var other = next["Observation"]![1]!["SystemCall"]!;
            var first = target[key]!.DeepClone();
            target[key] = other[key]!.DeepClone();
            other[key] = first;
            Assert.NotEqual(first.ToJsonString(), target[key]!.ToJsonString());
        }
        else target[key] = JsonNode.Parse(replacement);
        string prefix = $"B #{original["Step"]} {action}";
        var error = Assert.Throws<XunitException>(() => SessionTrace.CompareTurns("B", route, replay));
        Assert.StartsWith(prefix, error.Message);
        Assert.Contains("." + key, error.Message);
    }
}
