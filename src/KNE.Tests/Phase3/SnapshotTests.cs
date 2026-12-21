// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using KNE.Tests.Compatibility;
using Xunit;

namespace KNE.Tests.Phase3;

public sealed class SnapshotTests
{
    [Fact]
    public void PreviouslyCompiledSessionUsesTheOldDefaultsAndForwardedTypes()
    {
        var contracts = typeof(IRuntimeSession).Assembly;
        Assert.All(contracts.GetReferencedAssemblies(), reference =>
            Assert.True(reference.Name!.StartsWith("System.", StringComparison.Ordinal) ||
                reference.Name == "KNE.Scripting.Graph", reference.Name));
        var loader = new AssemblyLoadContext("KNE-057262c", isCollectible: true);
        try
        {
            var old = PluginTests.LoadLegacyPlugin(loader, "KNE", "SessionSnapshotContract");
            Assert.True((bool)old.GetType("LegacySnapshot", true)!.GetMethod("Check")!.Invoke(null, null)!);
        }
        finally { loader.Unload(); }
    }

    [Fact]
    public Task WindowRunsTheSameSessionAsTheConsole() => WorkspaceTabsTests.Sta(async () =>
    {
        using var copy = new CompatibilityProject("A");
        var project = await copy.LoadAsync();
        var created = new List<DeterministicSession>();
        await using var sessions = PlayerComposition.CreateSessions(_ =>
        {
            var session = new DeterministicSession();
            created.Add(session);
            return session.AsGameSession();
        });
        var window = new GameWindow(project, null, false, false, sessions);
        try
        {
            await Invoke("PrepareNextGameAsync", CancellationToken.None, false);
            var ready = window.PreparedSession;
            await Invoke("StartGameAsync");
            Assert.NotNull(ready);
            Assert.Equal("First", ready.Story.Text);
            Assert.Equal("Mira", ready.Story.Character!.Name);
            Assert.Same(ready.Story, ready.Story);
            Assert.Same(ready.Visuals, ready.Visuals);
            Assert.Equal("Mira", window.SpeakerText.Text);
        }
        finally { await window.CloseForProjectDeletionAsync(); }
        Assert.All(created, item => Assert.Equal(1, item.Disposals));

        Task Invoke(string name, params object[] args) =>
            (Task)typeof(GameWindow).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, args)!;
    });

    [Fact]
    public async Task CommandsPreserveArgumentsAndSeparateSaveFromCapture()
    {
        var fixture = new DeterministicSession();
        await using var session = fixture.AsGameSession().AsRuntimeSession();
        SessionCommand[] commands =
        [
            new SessionCommand.Start(), new SessionCommand.Advance(), new SessionCommand.Choose(2),
            new SessionCommand.Submit("ответ", true), new SessionCommand.Tick(0.25),
            new SessionCommand.Trigger("mouse", "A", "B", 3, 4, 1, 2, 0.5), new SessionCommand.Process("test")
        ];
        foreach (var command in commands)
        {
            await session.ExecuteAsync(command);
            Assert.Equal(command, fixture.LastCommand);
        }
        var point = await session.CaptureCheckpointAsync();
        Assert.Equal(0, fixture.Saves);
        await session.GetCheckpointAsync();
        Assert.Equal(1, fixture.Saves);
        await session.ExecuteAsync(new SessionCommand.Start());
        await session.RestoreAsync(point);
        Assert.Equal("Next", session.Snapshot.Story.Text);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            session.ExecuteAsync(new SessionCommand.Advance(), new CancellationToken(true)));
    }

    [Fact]
    public void SlotV1PreservesFieldsAndOmissionsAcrossBothBoundaries()
    {
        var original = JsonSerializer.Deserialize<GameCheckpoint>(CompatibilityProject.Baseline("quick.json"))!;
        var expected = JsonSerializer.SerializeToElement(original);
        var portable = SessionProjection.ToPortable(original);
        Assert.True(JsonElement.DeepEquals(expected, JsonSerializer.SerializeToElement(portable)));
        Assert.True(JsonElement.DeepEquals(expected, JsonSerializer.SerializeToElement(SessionProjection.ToHost(portable))));
    }

    [Fact]
    public async Task PublishedStateSurvivesMutationAndDocumentDisposal()
    {
        using var document = JsonDocument.Parse("""{"id":42}""");
        var state = document.RootElement;
        var entries = new List<DialogueHistoryEntry> { new(1, "", "line", false) };
        string[] options = ["yes"];
        var source = new Producer
        {
            Variables = state,
            DialogueJournal = new(new(1, 20), 1, entries),
            Story = new("choice", "", "?", options)
            {
                Triggers = [new()], TextEffect = new(), Character = new(), ChoiceOptions = [new("yes", true)]
            },
            Visuals = SceneVisuals.Empty with
            {
                Scene = new("main", "main", 1, new() { InitialState = state }),
                Shaders = ["wave"], UiConfigurations = [new("dialogue", new())],
                ScreenTexts = new Dictionary<string, string> { ["screen"] = "value" }
            }
        };
        await using var session = source.AsRuntimeSession();
        var first = session.Snapshot;
        Assert.Same(first, session.Snapshot);
        var checkpoint = await session.GetCheckpointAsync();
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(source.Visuals),
            JsonSerializer.SerializeToElement(SessionProjection.ToHost(first.Visuals))));
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(source.Story),
            JsonSerializer.SerializeToElement(SessionProjection.ToHost(first.Story))));
        await session.ExecuteAsync(new SessionCommand.Tick(0.1));
        Assert.Same(first.Visuals, session.Snapshot.Visuals);
        Assert.Same(first.DialogueJournal, session.Snapshot.DialogueJournal);
        Assert.NotSame(first.Story, session.Snapshot.Story);
        document.Dispose();
        entries.Clear();
        options[0] = "changed";
        source.Visuals.Shaders[0] = "changed";
        source.Visuals.Scene!.Settings.EntryTransition.Duration = 9;
        Assert.Equal("line", Assert.Single(first.DialogueJournal!.Entries).Text);
        Assert.Equal("yes", Assert.Single(first.Story.Options));
        Assert.Equal("wave", Assert.Single(first.Visuals.Shaders));
        Assert.Equal(1, first.Visuals.Scene!.Settings.EntryTransition.Duration);
        Assert.IsType<CharacterData>(first.Story.Character);
        Assert.IsType<TriggerData>(Assert.Single(first.Story.Triggers));
        Assert.IsType<TextEffectData>(first.Story.TextEffect);
        Assert.IsType<GameplayStyleData>(Assert.Single(first.Visuals.UiConfigurations).Style);
        Assert.Equal("value", first.Visuals.ScreenTexts["screen"]);
        var replay = Assert.Single(checkpoint.SystemResults!.Value);
        foreach (var json in new[] { first.Variables, first.Visuals.Scene.Settings.InitialState, checkpoint.State,
            checkpoint.Lists!.Value, replay.Arguments, replay.Value, Assert.Single(checkpoint.Rollback!.Value).State })
            Assert.Equal(42, json.GetProperty("id").GetInt32());
    }

    private sealed class Producer : IGameSession
    {
        public RuntimeWindowSettings WindowSettings => new("Test", 800, 600, "black");
        public required StoryFrame Story { get; set; }
        public required SceneVisuals Visuals { get; init; }
        public required DialogueJournalSnapshot DialogueJournal { get; init; }
        public required JsonElement Variables { get; init; }
        public Task TickAsync(double seconds, CancellationToken token)
        {
            Story = Story with { RemainingSeconds = 1 - seconds };
            return Task.CompletedTask;
        }

        public Task<GameCheckpoint> GetCheckpointAsync(CancellationToken token)
        {
            var point = new GameCheckpoint(1, "", "", 1, [], Story, Variables);
            return Task.FromResult(point with
            {
                Rollback = [point], DialogueJournal = DialogueJournal, Lists = Variables,
                SystemResults = [new("read", Variables, Variables, null)]
            });
        }

        public Task StartAsync(CancellationToken token) => throw new NotSupportedException();
        public Task AdvanceAsync(CancellationToken token) => throw new NotSupportedException();
        public Task ChooseAsync(int option, CancellationToken token) => throw new NotSupportedException();
        public Task ProcessCommandAsync(string command, CancellationToken token) => throw new NotSupportedException();
        public Task RestoreAsync(GameCheckpoint checkpoint, CancellationToken token) => throw new NotSupportedException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
