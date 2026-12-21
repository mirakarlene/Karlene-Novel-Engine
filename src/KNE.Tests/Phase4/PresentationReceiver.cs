// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;

namespace KNE.Tests.Phase4;

// Test owner only. The real host already serializes session operations.
// A replacement gets a new owner and generation, even for the same project.
internal sealed class PresentationReceiver(IRuntimeSession source, RuntimePresenter target) : IAsyncDisposable
{
    private readonly long generation = target.BeginSession();
    private readonly SemaphoreSlim operations = new(1, 1);
    private long version;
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
            return target.Apply(generation, ++version, confirmed, Area);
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
        try { await source.DisposeAsync(); }
        finally { operations.Dispose(); }
    }
}
