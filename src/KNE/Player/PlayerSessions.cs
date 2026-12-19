// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

// Snapshot the window options at creation. Creating a session does not start
// the worker, inspect files or ask the player for permissions.
internal sealed record SessionRequest(ProjectInfo Project, Action<string> Output, bool Preview = false,
    Func<SystemCall, CancellationToken, Task<SystemReply>>? SystemHost = null, Func<double>? PlayClock = null,
    int? DialogueSpeed = null, string? Language = null, RuntimeStartupLog? Log = null, bool ErrorHandler = false)
{
    internal IGameSession CreateWorker() => ErrorHandler
        ? new ProcessGameSession(Project, Output, executionLimit: TimeSpan.FromSeconds(4), pluginsEnabled: false)
        : new ProcessGameSession(Project, Output, preview: Preview)
        {
            SystemHost = SystemHost, PlayClock = PlayClock, InitialDialogueSpeed = DialogueSpeed,
            PresentationLanguage = Language, StartupLog = Log
        };
}

internal static class PlayerComposition
{
    internal static PlayerSessions CreateSessions() => new();
}

// One factory per player. Track candidates as well as published sessions:
// the window can close during preparation or while an old worker is exiting.
internal sealed class PlayerSessions : IAsyncDisposable
{
    private readonly HashSet<GameSessionOwner> live = [];
    private readonly Func<SessionRequest, (IGameSession Session, IAsyncDisposable Resource)> create;
    private readonly TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool closing;

    internal PlayerSessions(Func<SessionRequest, IGameSession>? create = null)
    {
        this.create = request =>
        {
            var session = create == null ? request.CreateWorker() : create(request);
            return (session, session);
        };
    }

    internal GameSessionOwner Create(SessionRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        lock (live)
        {
            ObjectDisposedException.ThrowIf(closing, this);
            var (session, resource) = create(request);
            var owner = new GameSessionOwner(session, resource, Remove);
            live.Add(owner);
            return owner;
        }
    }

    private void Remove(GameSessionOwner owner) { lock (live) live.Remove(owner); }

    public ValueTask DisposeAsync()
    {
        GameSessionOwner[] remaining;
        lock (live)
        {
            if (closing) return new(stopped.Task);
            closing = true;
            remaining = [.. live];
        }
        _ = StopAsync(remaining);
        return new(stopped.Task);
    }

    private async Task StopAsync(GameSessionOwner[] remaining)
    {
        try { await Task.WhenAll(remaining.Select(owner => owner.DisposeAsync().AsTask())).ConfigureAwait(false); }
        catch (Exception error) { stopped.TrySetException(error); return; }
        stopped.TrySetResult();
    }
}

internal sealed class GameSessionOwner(IGameSession session, IAsyncDisposable resource,
    Action<GameSessionOwner> removed) : IAsyncDisposable
{
    internal IGameSession Session { get; } = session;
    private readonly CancellationTokenSource lifetime = new();
    private readonly TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource? operation;
    private bool closing;

    // Only opening, starting and restoring use this gate. A prepared session
    // outlives the command that prepared it. Regular frames never enter here.
    internal async Task RunAsync(Func<CancellationToken, Task> action, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        TaskCompletionSource current;
        lock (lifetime)
        {
            ObjectDisposedException.ThrowIf(closing, this);
            if (operation != null) throw new InvalidOperationException("Сессия уже запускается.");
            operation = current = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
            await action(linked.Token);
            linked.Token.ThrowIfCancellationRequested();
        }
        finally
        {
            lock (lifetime) operation = null;
            current.TrySetResult();
        }
    }

    public ValueTask DisposeAsync()
    {
        Task pending;
        lock (lifetime)
        {
            if (closing) return new(stopped.Task);
            closing = true;
            pending = operation?.Task ?? Task.CompletedTask;
        }
        _ = StopAsync(pending);
        return new(stopped.Task);
    }

    private async Task StopAsync(Task pending)
    {
        try
        {
            try { lifetime.Cancel(); }
            finally
            {
                await pending.ConfigureAwait(false);
                await resource.DisposeAsync().ConfigureAwait(false);
            }
        }
        catch (Exception error) { stopped.TrySetException(error); return; }
        finally { lifetime.Dispose(); removed(this); }
        stopped.TrySetResult();
    }
}
