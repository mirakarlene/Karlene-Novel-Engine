// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;

namespace KNE.Tests.Phase4;

// A surface accepts the entire ordered screen list or rejects the frame before
// applying anything. This contract belongs to the test host, not to the v1 SDK.
internal sealed class TestSurface(Func<string, bool> supports, Action<PresentationUpdate> apply, Action release) : IDisposable
{
    internal void Present(PresentationUpdate update)
    {
        foreach (var id in update.State.Snapshot.PluginScreens)
            if (!supports(id)) throw new NotSupportedException("missing-screen: " + id);
        apply(update);
    }

    public void Dispose() => release();
}

// A new session gets a new generation. A replacement surface keeps the session,
// including a confirmed command whose first attempt at display failed.
internal sealed class PresentationReceiver(IRuntimeSession source, RuntimePresenter target) : IAsyncDisposable
{
    private readonly long generation = target.BeginSession();
    private readonly SemaphoreSlim operations = new(1, 1);
    private long version;
    private TestSurface? surface;

    internal async Task Replace(Func<TestSurface> create, CancellationToken token = default)
    {
        await operations.WaitAsync(token);
        try
        {
            var current = target.Current;
            if (current != null && current.Generation != generation)
                throw new InvalidOperationException("stale-session");
            var candidate = create();
            try
            {
                // A repaint uses only durable state. The old view stays live
                // until the candidate has accepted all requested screens.
                if (current != null) candidate.Present(new(current, PresentationEffects.None));
            }
            catch { candidate.Dispose(); throw; }
            var previous = surface;
            surface = candidate;
            previous?.Dispose();
        }
        finally { operations.Release(); }
    }
    internal PresentationArea Area { get; set; } = new("ru", 1280, 720);

    internal Task<PresentationUpdate?> Execute(SessionCommand command, CancellationToken token = default) =>
        Publish(() => source.ExecuteAsync(command, token), token);

    internal Task<PresentationUpdate?> Restore(SessionCheckpoint checkpoint) =>
        Publish(() => source.RestoreAsync(checkpoint), default);

    private async Task<PresentationUpdate?> Publish(Func<Task> operation, CancellationToken token)
    {
        await operations.WaitAsync(token);
        try
        {
            await operation();
            // The entire read belongs to this turn. Never poll individual host fields
            // from a frame callback, or acknowledge a command which threw.
            var confirmed = source.Snapshot;
            var update = target.Apply(generation, ++version, confirmed, Area);
            if (update is { } next) surface?.Present(next);
            return update;
        }
        finally { operations.Release(); }
    }

    internal async Task<SessionCheckpoint> Checkpoint(bool rollback)
    {
        await operations.WaitAsync();
        try { return rollback ? await source.CaptureCheckpointAsync() : await source.GetCheckpointAsync(); }
        finally { operations.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        await operations.WaitAsync();
        try
        {
            try { surface?.Dispose(); }
            finally { await source.DisposeAsync(); }
        }
        finally { operations.Dispose(); }
    }
}
