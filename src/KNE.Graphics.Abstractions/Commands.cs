// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;

namespace KNE.Graphics.Abstractions;

// All coordinates are in logical stage units, origin at the top left.
// Paint order is array order. Clip is applied in stage space, before projection.
public readonly record struct Rect(double X, double Y, double Width, double Height);
// Opaque keys are scoped to a project snapshot. Decode variants must not
// alias one another even if the source file has the same revision.
public readonly record struct Asset(string Id, long Revision, string Project = "prototype", string Variant = "original");
public enum PixelEncoding { Srgb8, Linear16F }
public enum AlphaMode { Premultiplied, Straight }
public enum BlendMode { SourceOver, Replace }
public readonly record struct ColorFormat(PixelEncoding Encoding, AlphaMode Alpha);
public readonly record struct TextureRequest(Asset Key, int Width, int Height, ColorFormat Format)
{
    // A snapshot revision still guards frame publication. The host can also
    // identify unchanged bytes across two independently validated snapshots.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? ContentRevision { get; init; }
}
public readonly record struct PixelRect(int X, int Y, int Width, int Height);
public enum Alignment { Left, Center, Right, Justify }

// Solid colours and text use straight 0xAARRGGBB sRGB. Decode to the
// destination colour space and premultiply exactly once for source-over.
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

// The preceding target is bound as Source. Other samplers use project
// texture keys. The backend resolves a program by key and entry point.
public readonly record struct Uniform(string Name, ImmutableArray<double> Values);
public readonly record struct TextureBinding(string Name, Asset Texture);
public sealed record ApplyProgram(Asset Program, string EntryPoint, string Source,
    ImmutableArray<TextureBinding> Textures, ImmutableArray<Uniform> Parameters, bool UsesTime) : Paint;
public readonly record struct Draw(Rect Bounds, Rect Clip, Paint Paint,
    double Opacity = 1, BlendMode Blend = BlendMode.SourceOver, string Layer = "scene");

public readonly record struct Projection(double Left, double Top, double ScaleX, double ScaleY)
{
    // Round the client extent once, separately from half-open scissors.
    public static int Physical(double dip, double dpi)
    {
        double pixels = Math.Round(dip * dpi, MidpointRounding.AwayFromZero);
        if (!(dip > 0 && dpi > 0 && pixels >= 1 && pixels <= int.MaxValue))
            throw new ArgumentOutOfRangeException(nameof(dip));
        return (int)pixels;
    }

    public (double X, double Y) Logical(double x, double y) => ((x-Left)/ScaleX, (y-Top)/ScaleY);

    // Round edges, never origin and size independently. A pixel belongs
    // to [left,right) iff its centre does, including at a half-pixel seam.
    public PixelRect Scissor(Rect logical, int width, int height)
    {
        static int Edge(double x, int limit) => (int)Math.Clamp(Math.Ceiling(x - .5), 0, limit);
        var r = Pixels(logical);
        int x = Edge(r.X, width), y = Edge(r.Y, height);
        return new(x, y, Edge(r.X + r.Width, width) - x, Edge(r.Y + r.Height, height) - y);
    }

    public Rect Pixels(Rect r) => new(Left + ScaleX * r.X, Top + ScaleY * r.Y, ScaleX * r.Width, ScaleY * r.Height);
}

public readonly record struct FrameId(long Session, long Publication, long Surface, long Frame);
public sealed record DrawingFrame(FrameId Id, Projection Projection, TimeSpan Time, FramePlan Plan)
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public ImmutableArray<Draw> Commands => Plan.Commands;
    public DrawingFrame WithCommands(ImmutableArray<Draw> commands) => this with { Plan = Plan.WithCommands(commands) };
}

// A receiver sees no session, file paths, native handles or callback into the game.
public interface IDrawingTarget
{
    void Present(DrawingFrame frame);
}
