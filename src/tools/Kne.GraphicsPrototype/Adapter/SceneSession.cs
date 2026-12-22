// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using Kne.GraphicsPrototype.Drawing;

namespace Kne.GraphicsPrototype.Adapter;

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

    // Only the command owner receives effects. Read the snapshot once, still
    // inside the operation gate, before another command can change the source.
    public Task<PresentationUpdate?> ExecuteAsync(long session, long version, PresentationArea area,
        IRuntimeSession source, SessionCommand command, CancellationToken token = default) =>
        ConfirmAsync(session, version, area, async ct =>
        {
            await source.ExecuteAsync(command, ct).ConfigureAwait(false);
            return source.Snapshot;
        }, token);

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

/// <summary>Owned by one window thread. Targets are borrowed from the host.</summary>
public sealed class SceneSurface(SceneSession session, IDrawingTarget target) : IDisposable
{
    private static long nextSurface;
    private readonly long generation = Interlocked.Increment(ref nextSurface);
    private long number;
    private DrawingFrame? pending;
    private PresentedState? last;
    private SceneTheme? lastTheme;
    private SceneResources? lastResources;
    private SceneContent? content;
    private bool closed;

    // Do not expose the old hit targets after a session change or new turn.
    public SceneContent? Content => ReferenceEquals(last, session.Current) ? content : null;

    public DrawingFrame? Prepare(GameViewport viewport, TimeSpan elapsed, SceneTheme theme,
        SceneResources resources, string draft = "")
    {
        ObjectDisposedException.ThrowIf(closed, this);
        // A minimized window or failed preparation must also invalidate any
        // earlier not-yet-presented frame, even at the same publication.
        pending = null;
        var state = session.Current;
        if (state == null || viewport.Width <= 0 || viewport.Height <= 0)
        {
            Forget();
            return null;
        }
        if (viewport.LogicalWidth != 1280 || viewport.LogicalHeight != 720 ||
            !(viewport.DpiX > 0 && viewport.DpiY > 0) ||
            !double.IsFinite(viewport.Width * viewport.DpiX) || !double.IsFinite(viewport.Height * viewport.DpiY))
            throw new ArgumentOutOfRangeException(nameof(viewport));

        if (!ReferenceEquals(last, state) || theme != lastTheme || !ReferenceEquals(resources, lastResources))
        {
            Forget();
            content = SceneBuilder.Build(state, theme, resources);
            last = state;
            lastTheme = theme;
            lastResources = resources;
        }
        var local = state.Frame(elapsed, draft);
        var origin = viewport.ToPixels(0, 0);
        var projection = new Projection(origin.X, origin.Y, viewport.Scale * viewport.DpiX, viewport.Scale * viewport.DpiY);
        return pending = new(new(state.Generation, state.Version, generation, ++number),
            projection, local.Elapsed, content!.At(local));
    }

    public bool TryPresent(DrawingFrame frame)
    {
        if (closed || !ReferenceEquals(pending, frame)) return false;
        pending = null;
        return session.Submit(frame, target);
    }

    private void Forget()
    {
        content = null;
        last = null;
        lastResources = null;
        lastTheme = null;
    }

    public void Dispose()
    {
        closed = true;
        pending = null;
        Forget();
    }
}
