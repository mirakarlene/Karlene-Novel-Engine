// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text.Json;
using Xunit;

namespace KNE.Tests.Phase3;

public sealed class HistoryTests
{
    private sealed class Executor : IStoryExecutor
    {
        internal readonly StoryHistory History;
        internal readonly List<StoryExecutionMode> Modes = [];
        internal Action? OnStart;
        internal Action? OnTurn;
        internal int Calls;
        public string FrameSignature { get; private set; } = "start";
        public bool TimedOut { get; set; }
        public Executor() => History = new(this);

        public void Start()
        {
            FrameSignature = "start";
            OnStart?.Invoke();
        }

        public bool Execute(StoryAction action, StoryExecutionMode mode, PluginInput? liveInput)
        {
            Modes.Add(mode);
            OnTurn?.Invoke();
            if (liveInput != null) liveInput.Handled = true;
            FrameSignature = action.Kind == "choose" ? $"branch-{action.Option}" : action.Kind;
            return liveInput?.Handled == true;
        }

        public SystemReplayEntry CallSystem(string operation, JsonElement arguments)
        {
            Calls++;
            return new(operation, arguments, JsonSerializer.SerializeToElement(42), null);
        }
    }

    [Fact]
    public void SameExecutorReplaysAllStepsOnceAndBranchesFromEarlierPosition()
    {
        var executor = new Executor();
        var history = executor.History;
        history.Start();
        history.Execute("text_speed", 30);
        history.Execute("tick", command: "0.25");
        var fork = history.Snapshot();
        history.Execute("choose", 1);
        history.Execute("input", command: "answer", cancel: true);
        history.Execute("command", command: "test");
        history.Execute("trigger", command: "{}");
        Assert.True(history.Execute("plugin_input", input: new("key", "A")));
        history.Execute("plugin_event_input", input: new("key", "B"));
        history.Execute("project_event", command: "{}");
        history.Execute("system_continue");
        history.Execute("advance");
        var all = history.Snapshot();
        Assert.Equal(11, all.Length);
        Assert.True(all[3].Cancel);
        Assert.True(JsonSerializer.Deserialize<PluginInput>(all[6].Command!)!.Handled);
        bool applied = false;
        Assert.Equal(30, history.Replay(all, null, "advance", 20, () => applied = true));
        Assert.True(applied);
        Assert.Equal(all, history.Snapshot());
        Assert.Equal(22, executor.Modes.Count);
        Assert.All(executor.Modes.Take(11), m => Assert.Equal(StoryExecutionMode.Live, m));
        Assert.All(executor.Modes.Skip(11), m => Assert.Equal(StoryExecutionMode.Replay, m));

        history.Replay(fork, null, "tick", null, () => { });
        history.Execute("choose", 2);
        Assert.Equal("branch-2", executor.FrameSignature);
        Assert.Equal(3, history.Count);
        Assert.Equal(new StoryAction("choose", "tick", 2), history.Snapshot()[2]);
    }

    [Fact]
    public void SystemResultsAreConsumedDuringStartupAndTurnsWithoutCallingTheHost()
    {
        var executor = new Executor();
        var history = executor.History;
        void Call() => Assert.Equal(42, history.CallSystem("read", JsonSerializer.SerializeToElement(new[] { "x" })).Value.GetInt32());
        executor.OnStart = executor.OnTurn = Call;
        history.Start();
        history.Execute("advance");
        var results = history.SystemResults();
        Assert.Equal(2, executor.Calls);
        history.Replay(history.Snapshot(), results, "advance", null, () => { });
        Assert.Equal(2, executor.Calls);
        Assert.Equal(results, history.SystemResults());
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("unused")]
    [InlineData("operation")]
    [InlineData("arguments")]
    [InlineData("extra")]
    public void SystemMismatchCannotBeSwallowedByTheExecutor(string fault)
    {
        var executor = new Executor();
        var history = executor.History;
        var args = JsonSerializer.SerializeToElement(new[] { 1 });
        var result = new SystemReplayEntry("read", args, args, null);
        executor.OnStart = () =>
        {
            if (fault == "unused") return;
            try
            {
                history.CallSystem(fault == "operation" ? "write" : "read",
                    fault == "arguments" ? JsonSerializer.SerializeToElement(new[] { 2 }) : args);
                if (fault == "extra") history.CallSystem("read", args);
            }
            catch (InvalidDataException) { /* Lua can convert host errors into return values. */ }
        };
        bool applied = false;
        Assert.Throws<InvalidDataException>(() =>
            history.Replay([], fault == "missing" ? [] : [result], "start", null, () => applied = true));
        Assert.False(applied);
        Assert.False(history.IsReplaying);
        Assert.Equal(0, executor.Calls);
        Assert.Null(history.SystemResults());
    }

    [Fact]
    public void InvalidStepFinalFrameCancellationAndTimeoutNeverConfirmAReplay()
    {
        var executor = new Executor();
        var history = executor.History;
        StoryAction[] route = [new("advance", "start"), new("choose", "advance", 1)];
        bool applied = false;
        void Commit() => applied = true;
        Assert.Throws<InvalidDataException>(() => history.Replay([route[0], route[0]], null, "advance", null, Commit));
        Assert.Single(executor.Modes);
        Assert.Throws<InvalidDataException>(() => history.Replay(route, null, "wrong", null, Commit));
        executor.TimedOut = true;
        Assert.Throws<TimeoutException>(() => history.Replay(route, null, "branch-1", null, Commit));
        executor.TimedOut = false;
        using var cts = new CancellationTokenSource();
        executor.OnTurn = cts.Cancel;
        Assert.Throws<OperationCanceledException>(() => history.Replay([route[0]], null, "advance", null, Commit, cts.Token));
        executor.OnTurn = () => throw new InvalidOperationException();
        Assert.Throws<InvalidOperationException>(() => history.Execute("advance"));
        Assert.False(history.IsReplaying);
        Assert.False(applied);
        Assert.Empty(history.Snapshot());
    }

    [Fact]
    public void ReplayBoundariesAreInclusive()
    {
        var history = new Executor().History;
        var steps = Enumerable.Repeat(new StoryAction("advance", "advance"), 10_000).ToArray();
        steps[0] = new("advance", "start");
        history.Replay(steps, [], "advance", null, () => { });
        Assert.Equal(10_000, history.Count);
        Assert.Throws<InvalidDataException>(() => history.Replay([.. steps, steps[0]], [], "start", null, () => { }));
        Assert.Throws<InvalidDataException>(() => history.Replay([], new SystemReplayEntry[4097], "start", null, () => { }));
    }

    [Fact]
    public void PortableRollbackDropsNestedHistoryAndKeepsTheNewestBranch()
    {
        var point = new SessionCheckpoint(1, "game", "scripts", 1, [], StorySnapshot.Empty,
            JsonSerializer.SerializeToElement(new { })) { DialogueJournal = new DialogueJournal().Snapshot };
        var history = new GameRollbackHistory<SessionCheckpoint>(2,
            p => p with { Rollback = null, DialogueJournal = null });
        history.Restore([point, point with { Seed = 2 }, point with { Seed = 3, Rollback = [point] }]);
        Assert.Equal(2, history.Count);
        Assert.Null(history.Peek().Rollback);
        Assert.Null(history.Peek().DialogueJournal);
        var saved = history.Snapshot();
        history.Pop();
        Assert.Equal(2, history.Peek().Seed);
        history.Push(point with { Seed = 4 });
        Assert.Equal(3, saved[1].Seed);
        Assert.Equal(4, history.Peek().Seed);
    }

    [Fact]
    public void JournalMergesLinesAndKeepsAbandonedChoicesWhileRewinding()
    {
        var journal = new DialogueJournal();
        journal.SetLimit(3);
        journal.Record("A", "line", false);
        var first = journal.Snapshot;
        journal.Record("A", "line two", false, sameLine: true);
        Assert.Equal("line", first.Entries[0].Text);
        var merged = journal.Snapshot;
        Assert.Equal(first.Position, merged.Position);
        Assert.Equal("line two", Assert.Single(merged.Entries).Text);
        journal.Record("", "answer", true);
        journal.Restore(journal.Snapshot.Rewind(merged.Position));
        journal.Record("", "other", true);
        Assert.True(journal.Snapshot.Entries[1].RolledBack);
        Assert.Equal(3, journal.Snapshot.Position.Id);
        var before = journal.Snapshot;
        Assert.Throws<InvalidDataException>(() => journal.Restore(before with { LastId = 0 }));
        Assert.Throws<InvalidDataException>(() => journal.SetLimit(-1));
        Assert.Same(before, journal.Snapshot);
        journal.SetLimit(1);
        Assert.Equal("other", Assert.Single(journal.Snapshot.Entries).Text);
        journal.SetLimit(0);
        journal.Record("", "ignored", false);
        Assert.Empty(journal.Snapshot.Entries);
    }
}
