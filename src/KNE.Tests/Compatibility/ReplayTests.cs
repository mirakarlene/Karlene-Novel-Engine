// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text.Json;
using Xunit;

namespace KNE.Tests.Compatibility;

public sealed class ReplayTests
{
    [Fact]
    public async Task B_TimedChoiceInputAndGraph()
    {
        using var copy = new CompatibilityProject("B");
        var project = await copy.LoadAsync();
        var store = new GameSaveStore(copy.Root);
        var persistent = new PersistentGameStore(store.DirectoryPath);
        var original = await LoadBaseline(store, copy.Root);

        // A draft in a worker deliberately disables checkpoints. Supply the seed to the local VM,
        // then test the on-disk slot in a normal worker without a draft in a separate test.
        var script = new EditorPreviewSource(project.MainScenePath, File.ReadAllText(project.MainScenePath), StepCommands: false, Seed: 1729);
        await using var runtime = new LuaRuntime(project, _ => { }, interactive: true, editorSource: script);
        await runtime.StartAsync();
        var start = await runtime.GetCheckpointAsync();
        Assert.Equal(1729, start.Seed);
        Assert.Equal(842, start.State.GetProperty("roll").GetInt32());
        Assert.Equal(new[] { "", "Дальше" }, runtime.Story.Options);
        await runtime.TickAsync(1.75);
        Assert.Equal(.25, runtime.Story.ChoiceTimer!.RemainingSeconds);
        await runtime.TickAsync(.25);
        Assert.Equal("input", runtime.Story.Kind);
        var history = new GameRollbackHistory(4);
        history.Push(await runtime.GetCheckpointAsync());
        await runtime.SubmitInputAsync("Мира");
        Assert.Equal("Lua:2:Мира", runtime.Story.Text);
        Assert.Equal("Мира", persistent.Get("last").GetString());
        await store.SaveAsync("quick", history.Attach(await runtime.GetCheckpointAsync()));
        var current = await store.LoadAsync("quick");
        // JSON object keys may be enumerated in any order by Lua. Arrays, commands and all values are significant.
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(original), JsonSerializer.SerializeToElement(current)));
        await runtime.AdvanceAsync();
        Assert.Equal("Граф", runtime.Story.Text);
        await runtime.RestoreAsync(start);
        await runtime.ChooseAsync(1);
        await runtime.SubmitInputAsync("Аня");
        Assert.Equal("Lua:1:Аня", runtime.Story.Text);
        Assert.Equal("Аня", persistent.Get("last").GetString());
    }

    [Fact]
    public async Task B_OldSlotInFreshWorker()
    {
        using var copy = new CompatibilityProject("B");
        var store = new GameSaveStore(copy.Root);
        var saved = await LoadBaseline(store, copy.Root);
        await using var session = new ProcessGameSession(await copy.LoadAsync(), _ => { }) { PlayClock = () => 0 };
        await session.RestoreAsync(saved);
        Assert.Equal("Lua:2:Мира", session.Story.Text);
        Assert.True(JsonElement.DeepEquals(saved.State, (await session.GetCheckpointAsync()).State));
        await session.AdvanceAsync();
        Assert.Equal("Граф", session.Story.Text);

        var history = new GameRollbackHistory(4);
        history.Restore(saved);
        await session.RestoreAsync(history.Peek());
        Assert.Equal("input", session.Story.Kind);
        await session.SubmitInputAsync("Ира");
        Assert.Equal("Lua:2:Ира", session.Story.Text);
        Assert.Equal("Ира", new PersistentGameStore(store.DirectoryPath).Get("last").GetString());
    }

    private static async Task<GameCheckpoint> LoadBaseline(GameSaveStore store, string root)
    {
        // Relocate only the project identity, including rollback entries. Preserve the old wire format.
        string json = CompatibilityProject.Baseline("quick.json")
            .Replace("\"ProjectPath\": \"$PROJECT\"", "\"ProjectPath\": " + JsonSerializer.Serialize(root));
        Directory.CreateDirectory(store.DirectoryPath);
        await File.WriteAllTextAsync(store.SlotPath("quick"), json);
        return await store.LoadAsync("quick");
    }
}
