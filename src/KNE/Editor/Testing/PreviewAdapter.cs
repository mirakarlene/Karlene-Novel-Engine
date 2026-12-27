// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE;

// One receiver per preview surface. It never advances the worker or plays audio.
// The editor owns the draft, replay position, available commands and animation policy.
internal sealed class PreviewAdapter
{
    private readonly RuntimePresenter presenter = new();
    private SessionSnapshotReader reader = new();
    private long generation;
    private long version;
    internal PresentedState? Current => presenter.Current;

    internal void Reset()
    {
        generation = presenter.BeginSession();
        reader = new();
        version = 0;
    }

    internal RuntimeSnapshot Capture(in SessionView view)
    {
        if (generation == 0) Reset();
        return reader.Publish(view);
    }

    internal (PresentedState State, PlayerChanges Changes) Project(RuntimeSnapshot snapshot, GameViewport viewport)
    {
        if (generation == 0) Reset();
        var previous = Current?.Snapshot;
        if (!ReferenceEquals(snapshot, previous)) version++;
        var state = presenter.Apply(generation, version, snapshot, Area(viewport))!.Value.State;
        var changes = PlayerChanges.Calculate(state, previous?.Window, previous?.Story, previous?.Visuals,
            preview: true, restoreImages: false, refreshScreen: false);
        return (state, changes);
    }

    internal void Resize(GameViewport viewport)
    {
        // Layout can complete after the first frame. Preserve its version and input focus.
        if (Current is { } current)
            presenter.Apply(generation, version, current.Snapshot, Area(viewport));
    }

    private static PresentationArea Area(GameViewport viewport) =>
        new("", viewport.Width, viewport.Height, viewport.RasterScale);
}
