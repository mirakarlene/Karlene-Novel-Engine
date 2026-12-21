// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using Microsoft.Extensions.DependencyInjection;

namespace KNE;

internal static class PlayerComposition
{
    private sealed class SessionInput
    {
        internal SessionRequest Request { get; set; } = null!;
    }

    internal static PlayerSessions CreateSessions(Func<SessionRequest, IGameSession>? create = null)
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => new SessionInput());
        services.AddScoped<IGameSession>(provider =>
        {
            var input = provider.GetRequiredService<SessionInput>().Request;
            return create == null ? input.CreateWorker() : create(input);
        });
        var root = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true, ValidateOnBuild = true
        });
        return new PlayerSessions(Open, root);

        (IGameSession, IAsyncDisposable) Open(SessionRequest request)
        {
            // Set the per-launch input before resolving the worker. Parallel
            // candidates never overwrite each other's project, log or callbacks.
            var scope = root.CreateAsyncScope();
            try
            {
                scope.ServiceProvider.GetRequiredService<SessionInput>().Request = request;
                var session = scope.ServiceProvider.GetRequiredService<IGameSession>();
                return (session, scope);
            }
            catch
            {
                // Only the input exists if the session constructor throws.
                scope.Dispose();
                throw;
            }
        }
    }
}

// One factory per player. Track candidates as well as published sessions:
// the window can close during preparation or while an old worker is exiting.
internal sealed class PlayerSessions : IAsyncDisposable
{
    private readonly HashSet<GameSessionOwner> live = [];
    private readonly Func<SessionRequest, (IGameSession Session, IAsyncDisposable Resource)> create;
    private readonly IAsyncDisposable? root;
    private readonly TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool closing;

    internal PlayerSessions(Func<SessionRequest, (IGameSession, IAsyncDisposable)> create, IAsyncDisposable root)
    {
        this.create = create;
        this.root = root;
    }

    // Manual control for the same lifetime and activation logic, without DI.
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
            // The same console serves several owners. Retire this particular
            // callback before cancellation or a delayed plugin log can arrive.
            var output = new SessionOutput(request.Output);
            var (session, resource) = create(request with { Output = output.Write });
            var owner = new GameSessionOwner(session, resource, output, Remove);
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
        try
        {
            try { await Task.WhenAll(remaining.Select(owner => owner.DisposeAsync().AsTask())).ConfigureAwait(false); }
            finally { if (root != null) await root.DisposeAsync().ConfigureAwait(false); }
        }
        catch (Exception error) { stopped.TrySetException(error); return; }
        stopped.TrySetResult();
    }
}

internal sealed class SessionOutput(Action<string> write)
{
    private Action<string>? sink = write;
    internal void Write(string line) => Volatile.Read(ref sink)?.Invoke(line);
    internal void Stop() => Interlocked.Exchange(ref sink, null);
}

internal sealed class GameSessionOwner(IGameSession session, IAsyncDisposable resource, SessionOutput output,
    Action<GameSessionOwner> removed) : IAsyncDisposable
{
    internal IGameSession Session { get; } = session;
    internal void RetireOutput() => output.Stop();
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
            output.Stop();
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
