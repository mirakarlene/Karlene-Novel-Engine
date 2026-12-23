// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using KNE.Graphics.Abstractions;

namespace KNE.Rendering;

/// <summary>One ordered stream of confirmed publications, independent of the number of views.</summary>
public sealed class SceneSession
{
    private readonly RuntimePresenter presenter = new();
    private readonly Lock sync = new();
    private SemaphoreSlim turns = new(1, 1);
    private long generation;
    private string? project;
    private long revision;

    public long BeginSession(string project = "prototype")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        lock (sync)
        {
            // An old transport may still be awaiting a reply. New commands
            // must not queue behind it. Queued old turns observe the new epoch.
            this.project = project;
            revision = -1;
            turns = new(1, 1);
            return generation = presenter.BeginSession();
        }
    }

    // Closing a playback invalidates its outstanding receives, including
    // sources that ignore cancellation. An older host cannot end its successor.
    public void EndSession(long id)
    {
        lock (sync)
        {
            if (id == 0 || generation != id) return;
            generation = 0;
            project = null;
            presenter.BeginSession();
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
            lock (sync) return session == generation ? presenter.Apply(session, version, snapshot, area) : null;
        }
        finally { gate.Release(); }
    }

    // Only a complete plan can advance the resource revision. A late
    // loader or another window cannot revive a previous project or plan.
    internal bool Accept(PresentedState state, FramePlan plan)
    {
        lock (sync)
        {
            if (!ReferenceEquals(presenter.Current, state) || project != plan.Project || plan.Revision < revision)
                return false;
            revision = plan.Revision;
            return true;
        }
    }

    internal bool IsCurrent(PresentedState state, FramePlan plan)
    {
        lock (sync) return ReferenceEquals(presenter.Current, state) &&
            project == plan.Project && revision == plan.Revision;
    }

    internal bool Submit(DrawingFrame frame, IDrawingTarget target)
    {
        // Serialize the final generation check with session invalidation.
        // Present only accepts commands. It must not wait on the transport.
        lock (sync)
        {
            if (presenter.Current is not { } current || current.Generation != frame.Id.Session ||
                current.Version != frame.Id.Publication || frame.Plan.Project != project ||
                frame.Plan.Revision != revision) return false;
            target.Present(frame);
            return true;
        }
    }
}
