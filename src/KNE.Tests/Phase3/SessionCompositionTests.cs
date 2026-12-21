// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using KNE.Tests.Compatibility;
using Xunit;

namespace KNE.Tests.Phase3;

public sealed class SessionCompositionTests
{
    private static Process Track(ProcessGameSession session)
    {
        var handle = Process.GetProcessById(Assert.IsType<int>(session.WorkerProcessId));
        Assert.False(handle.HasExited);
        return handle;
    }

    [Fact]
    public async Task ReplacingAndDisposingWorkerClosesAllRedirectedPipes()
    {
        using var copy = new CompatibilityProject("B");
        var project = await copy.LoadAsync();
        await using var session = new ProcessGameSession(project, _ => { });
        await session.RestoreAsync(await SessionTests.Initial(project));
        await session.TickAsync(1.75);

        // Hold the original streams strongly so a finalizer cannot hide a leak.
        // Track() opens another OS handle and has no access to the actual pipes.
        Process Current() => Assert.IsType<Process>(typeof(ProcessGameSession)
            .GetField("worker", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(session));
        static Action CheckClosed(Process process)
        {
            var input = process.StandardInput.BaseStream;
            var output = process.StandardOutput.BaseStream;
            var errors = process.StandardError.BaseStream;
            Assert.True(input.CanWrite && output.CanRead && errors.CanRead);
            return () =>
            {
                Assert.False(input.CanWrite);
                Assert.False(output.CanRead);
                Assert.False(errors.CanRead);
            };
        }

        var first = Current();
        var checkFirst = CheckClosed(first);
        first.Kill();
        await first.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        await session.TickAsync(0.25);
        Assert.Equal("input", session.Story.Kind);
        Assert.NotSame(first, Current());
        checkFirst();

        var checkReplacement = CheckClosed(Current());
        await session.DisposeAsync();
        checkReplacement();
    }

    private static Task Invoke(GameWindow window, string name, params object[] args) =>
        (Task)typeof(GameWindow).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, args)!;

    [Fact]
    public Task PreparedWorkerBecomesActiveAndBothGenerationsExitBeforeCloseReturns() => WorkspaceTabsTests.Sta(async () =>
    {
        using var copy = new CompatibilityProject("A");
        var project = await copy.LoadAsync();
        var clients = new List<ProcessGameSession>();
        await using var sessions = PlayerComposition.CreateSessions(request =>
        {
            var client = request.CreateWorker();
            clients.Add(client);
            return client;
        });
        var window = new GameWindow(project, new GameSaveStore(copy.Root).WithInstantDialogue(), false, false, sessions);
        try
        {
            var menu = Assert.Single(clients);
            Assert.Null(menu.WorkerProcessId);
            await menu.InspectOpeningAsync(default);
            using var old = Track(menu);
            await Invoke(window, "PrepareNextGameAsync", CancellationToken.None, false);
            var warmed = Assert.IsType<ProcessGameSession>(window.PreparedSession);
            using var active = Track(warmed);
            Assert.NotEqual(old.Id, active.Id);
            await Invoke(window, "StartGameAsync");
            Assert.True(old.HasExited);
            Assert.Equal(2, clients.Count);
            Assert.Null(window.PreparedSession);
            Assert.Equal(active.Id, warmed.WorkerProcessId);
            Assert.False(active.HasExited);
            Assert.NotEqual(StoryFrame.Empty, warmed.Story);

            await Invoke(window, "PrepareNextGameAsync", CancellationToken.None, false);
            using var next = Track(Assert.IsType<ProcessGameSession>(window.PreparedSession));
            Assert.Equal(3, clients.Count);
            Assert.False(active.HasExited);
            await window.CloseForProjectDeletionAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(active.HasExited);
            Assert.True(next.HasExited);
            Assert.All(clients, client => Assert.Null(client.WorkerProcessId));
            Assert.Null(window.PreparedSession);
        }
        finally { await window.CloseForProjectDeletionAsync(); }
    });

    [Fact]
    public async Task FailedCandidateAndIsolatedErrorScriptDoNotReplaceLiveGame()
    {
        using var fixture = new TempProject();
        fixture.Write("game/scenes/main.krl", "function main() d(nil,'active') d(nil,'continued') end");
        fixture.Write("game/scripts/error.lua", "return 'handled: ' .. project_event.message");
        var project = await fixture.LoadAsync();
        project.Configuration.EntryPoints!.ErrorScript = "game/scripts/error.lua";
        fixture.Write("project.json", JsonSerializer.Serialize(project.Configuration, ProjectConfiguration.JsonOptions));
        await using var sessions = PlayerComposition.CreateSessions();
        var request = new SessionRequest(project, _ => { });
        var active = sessions.Create(request, default);
        await active.RunAsync(active.Session.StartAsync, default);
        using var live = Track(Assert.IsType<ProcessGameSession>(active.Session));

        var draft = new EditorPreviewSource("game/scenes/main.krl", "function main() error('candidate failed') end", StepCommands: false);
        await using var candidate = sessions.Create(request with { EditorSource = draft }, default);
        var broken = Assert.IsType<ProcessGameSession>(candidate.Session);
        await broken.InspectOpeningAsync(default);
        using var rejected = Track(broken);
        var error = await Assert.ThrowsAnyAsync<Exception>(() => candidate.RunAsync(broken.StartAsync, default));
        Assert.Contains("candidate failed", error.Message);
        await candidate.DisposeAsync();
        Assert.True(rejected.HasExited);
        Assert.Equal("active", active.Session.Story.Text);

        await using var fallback = sessions.Create(request with { ErrorHandler = true, EditorSource = draft,
            SystemHost = (_, _) => throw new InvalidOperationException("Inherited the failed game's host") }, default);
        var handler = Assert.IsType<ProcessGameSession>(fallback.Session);
        Assert.Equal(TimeSpan.FromSeconds(4), handler.ExecutionLimit);
        Assert.Null(handler.SystemHost);
        await fallback.RunAsync(async token => Assert.Equal("handled: test",
            await handler.RunProjectEventAsync(new("error", "test"), token)), default);
        using var isolated = Track(handler);
        Assert.NotEqual(live.Id, isolated.Id);
        await fallback.DisposeAsync();
        Assert.True(isolated.HasExited);
        await active.Session.AdvanceAsync();
        Assert.Equal("continued", active.Session.Story.Text);
        await sessions.DisposeAsync();
        Assert.True(live.HasExited);
    }

    [Fact]
    public async Task ErrorRoleCannotInheritEnabledProjectPlugins()
    {
        using var copy = new CompatibilityProject("E");
        var request = new SessionRequest(await copy.LoadAsync(), _ => { }, PluginsEnabled: true);
        await using var sessions = PlayerComposition.CreateSessions();
        await using var normal = sessions.Create(request, default);
        await using var error = sessions.Create(request with { ErrorHandler = true }, default);
        await normal.RunAsync(normal.Session.StartAsync, default);
        await error.RunAsync(error.Session.StartAsync, default);
        using var active = Track(Assert.IsType<ProcessGameSession>(normal.Session));
        using var fallback = Track(Assert.IsType<ProcessGameSession>(error.Session));
        Assert.Equal("player-v1", normal.Session.Story.Text);
        Assert.Equal("blocked", error.Session.Story.Text);
        await sessions.DisposeAsync();
        Assert.True(active.HasExited);
        Assert.True(fallback.HasExited);
    }

    [Fact]
    public async Task DisposalJoinsCancelledHostCallBeforeReleasingCommandGate()
    {
        using var fixture = new TempProject();
        fixture.Write("game/scenes/main.krl", "function main() d(nil,'ready') enable_console() d(nil,'late') end");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelling = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<SystemReply> Host(SystemCall call, CancellationToken token)
        {
            Assert.Equal("enable_console", call.Operation);
            entered.SetResult();
            try { await Task.Delay(Timeout.Infinite, token); }
            finally
            {
                cancelling.SetResult();
                await release.Task;
            }
            throw new InvalidOperationException("Should have been cancelled");
        }
        await using var sessions = PlayerComposition.CreateSessions();
        var owner = sessions.Create(new(await fixture.LoadAsync(), _ => { }, SystemHost: Host), default);
        var client = Assert.IsType<ProcessGameSession>(owner.Session);
        await owner.RunAsync(client.StartAsync, default);
        using var worker = Track(client);
        var busy = client.AdvanceAsync();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var queued = client.GetCheckpointAsync();
            var closing = sessions.DisposeAsync().AsTask();
            await cancelling.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(closing.IsCompleted);
            Assert.Same(closing, sessions.DisposeAsync().AsTask());
            release.SetResult();
            await closing.WaitAsync(TimeSpan.FromSeconds(5));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => busy);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
            Assert.True(worker.HasExited);
            Assert.Equal("ready", client.Story.Text);
            await Assert.ThrowsAsync<ObjectDisposedException>(() => client.StartAsync());
        }
        finally { release.TrySetResult(); }
    }
}
