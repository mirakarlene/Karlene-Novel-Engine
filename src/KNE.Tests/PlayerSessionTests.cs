// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Reflection;
using KNE.Tests.Compatibility;
using Xunit;
using static KNE.Tests.WorkspaceTabsTests;

namespace KNE.Tests;

public sealed class PlayerSessionTests
{
    private static PlayerSessions Factory(bool container, Func<SessionRequest, IGameSession>? create = null) =>
        container ? PlayerComposition.CreateSessions(create) : new PlayerSessions(create);

    private sealed class Probe
    {
        internal readonly List<Session> Created = [];
        internal event Action? Changed;
        internal int Subscriptions => Changed?.GetInvocationList().Length ?? 0;
        internal IGameSession Create(SessionRequest request)
        {
            var session = new Session(request.Project, this);
            Created.Add(session);
            Changed += session.OnChanged;
            return session;
        }
    }

    private sealed class Session(ProjectInfo project, Probe probe) : IGameSession, ISessionOpening
    {
        internal int Disposals;
        internal int Starts;
        internal Func<CancellationToken, Task>? Preparing;
        internal Func<Task>? Releasing;
        internal bool FailStart;
        internal void OnChanged() { }
        public RuntimeWindowSettings WindowSettings => project.Engine.RuntimeDefaults(project.Title);
        public StoryFrame Story => StoryFrame.Empty;
        public SceneVisuals Visuals => SceneVisuals.Empty;
        public Task<ProjectOpening> InspectOpeningAsync(CancellationToken token) =>
            Task.FromResult(new ProjectOpening("main", false));
        public Task PrepareOpeningAsync(CancellationToken token) => Preparing?.Invoke(token) ?? Task.CompletedTask;
        public void ConfigureDialogue(int speed, string? language) { }
        public Task StartPreMenuAsync(CancellationToken token) => StartAsync(token);
        public Task StartAsync(CancellationToken token = default)
        {
            Starts++;
            return FailStart ? Task.FromException(new InvalidOperationException("start")) : Task.CompletedTask;
        }
        public Task AdvanceAsync(CancellationToken token = default) => throw new NotSupportedException();
        public Task ChooseAsync(int option, CancellationToken token = default) => throw new NotSupportedException();
        public Task ProcessCommandAsync(string command, CancellationToken token = default) => throw new NotSupportedException();
        public Task<GameCheckpoint> GetCheckpointAsync(CancellationToken token = default) => throw new NotSupportedException();
        public Task RestoreAsync(GameCheckpoint checkpoint, CancellationToken token = default) => throw new NotSupportedException();
        public async ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref Disposals);
            if (Releasing != null) await Releasing();
            probe.Changed -= OnChanged;
        }
    }

    private static Task Invoke(GameWindow window, string name, params object[] args) =>
        (Task)typeof(GameWindow).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, args)!;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ReplacingPreparedSessionAndClosingDuringHandoffReleasesAllOwners(bool container) => Sta(async () =>
    {
        using var copy = new CompatibilityProject("A");
        var project = await copy.LoadAsync();
        var probe = new Probe();
        await using var sessions = Factory(container, probe.Create);
        var window = new GameWindow(project, null, false, false, sessions);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await Invoke(window, "PrepareNextGameAsync", CancellationToken.None, false);
            Assert.Same(probe.Created[1], window.PreparedSession);
            await Invoke(window, "PrepareNextGameAsync", CancellationToken.None, false);
            Assert.Equal(1, probe.Created[1].Disposals);
            Assert.Same(probe.Created[2], window.PreparedSession);
            Assert.Equal(2, probe.Subscriptions);

            // Hold the old session between the two closed checks in ReplaceSessionAsync.
            probe.Created[0].Releasing = () => release.Task;
            var start = Invoke(window, "StartGameAsync");
            Assert.Equal(1, probe.Created[2].Starts);
            Assert.Equal(1, probe.Created[0].Disposals);
            var close = window.CloseForProjectDeletionAsync();
            Assert.False(close.IsCompleted);
            release.TrySetResult();
            await Task.WhenAll(close, start, window.CloseForProjectDeletionAsync());
            Assert.Null(window.PreparedSession);
            Assert.All(probe.Created, s => Assert.Equal(1, s.Disposals));
            Assert.Equal(0, probe.Subscriptions);
        }
        finally { release.TrySetResult(); await window.CloseForProjectDeletionAsync(); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CloseCancelsPreparationAndWaitsForItsFinallyBeforeDisposing(bool container) => Sta(async () =>
    {
        using var copy = new CompatibilityProject("A");
        var project = await copy.LoadAsync();
        var probe = new Probe();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool finished = false;
        await using var sessions = Factory(container, request =>
        {
            var session = (Session)probe.Create(request);
            session.Preparing = async token =>
            {
                entered.SetResult();
                try { await Task.Delay(Timeout.Infinite, token); }
                finally { finished = session.Disposals == 0; }
            };
            return session;
        });
        var window = new GameWindow(project, null, false, false, sessions);
        try
        {
            var opening = Invoke(window, "PrepareNextGameAsync", CancellationToken.None, false);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await window.CloseForProjectDeletionAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
            Assert.True(finished);
            Assert.Null(window.PreparedSession);
            Assert.All(probe.Created, s => Assert.Equal(1, s.Disposals));
            Assert.Equal(0, probe.Subscriptions);
        }
        finally { await window.CloseForProjectDeletionAsync(); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedCandidateDoesNotReleaseSiblingOrPreventReopening(bool container)
    {
        using var copy = new CompatibilityProject("A");
        var request = new SessionRequest(await copy.LoadAsync(), _ => { });
        var probe = new Probe();
        for (int pass = 0; pass < 2; pass++)
        {
            await using var sessions = Factory(container, probe.Create);
            Assert.Throws<OperationCanceledException>(() => sessions.Create(request, new(true)));
            var active = sessions.Create(request, default);
            await using (var candidate = sessions.Create(request, default))
            {
                Assert.NotSame(active.Session, candidate.Session);
                var fake = Assert.IsType<Session>(candidate.Session);
                fake.FailStart = true;
                await Assert.ThrowsAsync<InvalidOperationException>(() => candidate.RunAsync(fake.StartAsync, default));
            }
            Assert.Equal(1, probe.Subscriptions);
            await active.RunAsync(active.Session.StartAsync, default);
            await sessions.DisposeAsync();
            await active.DisposeAsync();
            Assert.Throws<ObjectDisposedException>(() => sessions.Create(request, default));
            Assert.Equal(0, probe.Subscriptions);
        }
        Assert.Equal(4, probe.Created.Count);
        Assert.All(probe.Created, s => Assert.Equal(1, s.Disposals));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CloseProjectWithLivePreviewAndReopen(bool container) => Sta(async () =>
    {
        using var copy = new CompatibilityProject("A");
        var project = await copy.LoadAsync();
        for (int pass = 0; pass < 2; pass++)
        {
            await using var sessions = Factory(container);
            var window = new GameWindow(project, null, true, false, sessions);
            try
            {
                await Invoke(window, "PrepareNextGameAsync", CancellationToken.None, false);
                var prepared = Assert.IsType<ProcessGameSession>(window.PreparedSession);
                using var process = System.Diagnostics.Process.GetProcessById(prepared.WorkerProcessId!.Value);
                Assert.False(process.HasExited);
                await window.CloseForProjectDeletionAsync();
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(process.HasExited);
                Assert.Null(window.PreparedSession);
            }
            finally { await window.CloseForProjectDeletionAsync(); }
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetiringOwnerCannotWriteToTheNextConsoleEvenDuringCleanup(bool container)
    {
        using var copy = new CompatibilityProject("A");
        var probe = new Probe();
        var outputs = new List<Action<string>>();
        var lines = new List<string>();
        await using var sessions = Factory(container, request =>
        {
            outputs.Add(request.Output);
            return probe.Create(request);
        });
        var request = new SessionRequest(await copy.LoadAsync(), lines.Add);
        var previous = sessions.Create(request, default);
        var next = sessions.Create(request, default);
        outputs[0]("initial");
        previous.RetireOutput();
        outputs[0]("late");
        outputs[1]("new");
        probe.Created[1].Releasing = () =>
        {
            outputs[1]("during disposal");
            return Task.CompletedTask;
        };
        await sessions.DisposeAsync();
        outputs[0]("retained callback");
        outputs[1]("closed");
        Assert.Equal(new[] { "initial", "new" }, lines);
        Assert.Equal(0, probe.Subscriptions);
        Assert.All(probe.Created, session => Assert.Equal(1, session.Disposals));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisposalFailureIsSharedAndDoesNotSkipSibling(bool container)
    {
        using var copy = new CompatibilityProject("A");
        var request = new SessionRequest(await copy.LoadAsync(), _ => { });
        var probe = new Probe();
        var sessions = Factory(container, probe.Create);
        var broken = sessions.Create(request, default);
        ((Session)broken.Session).Releasing = () => Task.FromException(new InvalidOperationException("cleanup"));
        var sibling = sessions.Create(request, default);
        var first = sessions.DisposeAsync().AsTask();
        Assert.Same(first, sessions.DisposeAsync().AsTask());
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => first);
        Assert.Equal("cleanup", error.Message);
        await sibling.DisposeAsync();
        Assert.All(probe.Created, s => Assert.Equal(1, s.Disposals));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConstructorFailureLeavesOtherScopesUsable(bool container)
    {
        using var copy = new CompatibilityProject("A");
        var request = new SessionRequest(await copy.LoadAsync(), _ => { });
        var probe = new Probe();
        await using var sessions = Factory(container, input =>
            input.Preview ? throw new InvalidOperationException("preview") : probe.Create(input));
        Assert.Throws<InvalidOperationException>(() => sessions.Create(request with { Preview = true }, default));
        await using var next = sessions.Create(request, default);
        Assert.Same(Assert.Single(probe.Created), next.Session);
    }
}
