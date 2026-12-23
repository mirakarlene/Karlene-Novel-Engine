// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;

namespace KNE.Graphics.Abstractions;

// A null plane is absent. A plane with a null picture paints opaque black,
// which can itself slide across a picture in a two-stage transition.
// Bounds and clips are normalized to the stage, independent of the window.
public sealed record TransitionPlane(DrawingFrame? Picture)
{
    public Rect Bounds { get; init; } = new(0,0,1,1);
    public double Opacity { get; init; } = 1;
    public ImmutableArray<Rect> Clips { get; init; } = [];
    public int TileRows { get; init; }
    public int PixelBlock { get; init; }
    public EffectKernel? Kernel { get; init; }
    public ImmutableArray<Uniform> Parameters { get; init; } = [];
}

// A replacement can use the previous composite as a frozen input. No
// borrowed texture, device, timer or mutable session crosses this boundary.
public sealed record FrameTransition(TransitionPlane? Back, TransitionPlane? Front, double Progress);
