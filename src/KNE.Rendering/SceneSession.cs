// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using Graphics.Abstractions;

namespace KNE.Rendering;

/// <summary>One ordered stream of confirmed publications, independent of the number of views.</summary>
public sealed class SceneSession
{
    private readonly RuntimePresenter presenter = new();
    private readonly Lock sync = new();
    private SemaphoreSlim turns = new(1, 1);
    private long generation;

    public long BeginSession()
    {
        lock (sync)
        {
            // An old transport may still be awaiting a reply. New commands
            // must not queue behind it. Queued old turns observe the new epoch.
            turns = new(1, 1);
            return generation = presenter.BeginSession();
        }
    }

    public PresentedState? Current { get { lock (sync) return presenter.Current; } }

    public async Task<PresentationUpdate?> ConfirmAsync(long session, long version, PresentationArea area,
        Func<CancellationToken, Task<RuntimeSnapshot>> receive, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);
        SemaphoreSlim gate;
        lock (sync)
        {
            if (session == 0 || session != generation) return null;
            gate = turns;
        }
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            lock (sync)
            {
                if (session != generation) return null;
                if (presenter.Current is { } current && current.Version >= version)
                {
                    // A retry can carry freshly decoded data. Never resubmit the
                    // operation or replace the object already bound to this id.
                    return current.Version == version ? new(current, PresentationEffects.None) : null;
                }
            }
            var snapshot = await receive(token).ConfigureAwait(false);
            lock (sync) return presenter.Apply(session, version, snapshot, area);
        }
        finally { gate.Release(); }
    }

    internal bool Submit(DrawingFrame frame, IDrawingTarget target)
    {
        // Serialize the final generation check with session invalidation.
        // Present only accepts commands. It must not wait on the transport.
        lock (sync)
        {
            if (presenter.Current is not { } current || current.Generation != frame.Id.Session ||
                current.Version != frame.Id.Publication) return false;
            target.Present(frame);
            return true;
        }
    }
}
