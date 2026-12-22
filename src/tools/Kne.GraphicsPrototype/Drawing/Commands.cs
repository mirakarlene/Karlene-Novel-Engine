// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;

namespace Kne.GraphicsPrototype.Drawing;

// All coordinates are in logical stage units, origin at the top left.
// Paint order is array order. Clip is applied in stage space, before projection.
public readonly record struct Rect(double X, double Y, double Width, double Height);
public readonly record struct Asset(string Id, long Revision);
public enum Alignment { Left, Center, Right, Justify }
public enum Filter { Invert, Scanlines }

public abstract record Paint;
public sealed record Rectangle(uint Argb, double Radius = 0, uint Stroke = 0, double Thickness = 0) : Paint;
public sealed record Image(Asset Texture) : Paint;
public sealed record TextSpan(int Start, int Length, int Weight, bool Italic, double Size, uint Argb);
public sealed record Text(string Value, string Family, string Language, double Size, int Weight, uint Argb,
    ImmutableArray<TextSpan> Spans, Alignment Alignment = Alignment.Left) : Paint
{
    // Shape the complete string first. Only the UTF-16 range below is visible.
    public int Start { get; init; }
    public int Length { get; init; } = Value.Length;
}

// A filter consumes the preceding composition inside the clip, including text.
public sealed record ApplyFilter(Asset Program, Filter Operation) : Paint;
public readonly record struct Draw(Rect Bounds, Rect Clip, Paint Paint);

public readonly record struct Projection(double Left, double Top, double ScaleX, double ScaleY)
{
    public Rect Pixels(Rect r) => new(Left + ScaleX * r.X, Top + ScaleY * r.Y, ScaleX * r.Width, ScaleY * r.Height);
}

public readonly record struct FrameId(long Session, long Publication, long Surface, long Frame);
public sealed record DrawingFrame(FrameId Id, Projection Projection, TimeSpan Time, ImmutableArray<Draw> Commands);

// A receiver sees no session, file paths, native handles or callback into the game.
public interface IDrawingTarget
{
    void Present(DrawingFrame frame);
}
