// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;

namespace KNE.Graphics.Abstractions;

public readonly record struct LineMetrics(int Start, int Length, double Baseline, double Advance, double Height);
public readonly record struct TextHit(int Start, int Length, int Line, Rect Bounds);

// Coordinates are relative to the label. The host resolves links or other
// actions from source UTF-16 indices, with no callbacks into the GPU.
public sealed record TextMetrics(ImmutableArray<LineMetrics> Lines, ImmutableArray<TextHit> Clusters)
{
    public double InkTop { get; init; }

    public TextHit? Hit(Draw label, Projection projection, double pixelX, double pixelY)
    {
        if (label.Paint is not Text text || label.Opacity * label.GroupOpacity <= 0) return null;
        var (x, y) = projection.Logical(pixelX, pixelY);
        var clip = label.Clip;
        if (x < clip.X || x >= clip.X + clip.Width || y < clip.Y || y >= clip.Y + clip.Height) return null;
        x -= label.Bounds.X;
        y -= label.Bounds.Y;
        foreach (var hit in Clusters)
        {
            if (hit.Start < text.Start || hit.Start + hit.Length > text.Start + text.Length) continue;
            var b = hit.Bounds;
            if (x >= b.X && x < b.X + b.Width && y >= b.Y && y < b.Y + b.Height) return hit;
        }
        return null;
    }
}

public interface ITextMetrics
{
    TextMetrics Measure(Rect bounds, Text text);
}
