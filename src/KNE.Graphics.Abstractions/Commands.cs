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
public sealed record Rectangle(uint Argb, double Radius = 0, uint Stroke = 0, double Thickness = 0) : Paint
{
    // Match WPF SnapsToDevicePixels for button borders without rounding
    // the logical layout or changing hit testing and child positions.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool SnapToPixels { get; init; }
    // The fill may retain its authored radius after rounding the stroke.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? FillRadius { get; init; }
}
public sealed record Image(Asset Texture, double Angle = 0) : Paint;
public enum PatternKind { Waves, Dots, Grid }
public sealed record Pattern(PatternKind Kind, uint Argb, double Amplitude, double Phase = 0) : Paint;
// Dynamic phase and hover are paint state. They never participate in shaping.
public sealed record GlyphMotion(string Kind, double Speed, bool Loop, uint First, uint Second);
public sealed record RichInk(bool Normal, bool ExplicitColor, string? Ruby, string? Phonetic, string? Spoiler,
    bool Shadow, bool Glow, bool Outline, double Rotation, double Scale);
public sealed record TextSpan(int Start, int Length, int Weight, bool Italic, double Size, uint Argb)
{
    public double Spacing { get; init; }
    public string? Language { get; init; }
    public string? Family { get; init; }
    public string? Direction { get; init; }
    public bool Strike { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RichInk? Decoration { get; init; }
}
public sealed record Text(string Value, string Family, string Language, double Size, int Weight, uint Argb,
    ImmutableArray<TextSpan> Spans, Alignment Alignment = Alignment.Left) : Paint
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GlyphMotion? Motion { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double Seconds { get; init; }
    // Story animation samples the publication clock of the drawing frame.
    // Explicit phases in standalone commands and older recordings still
    // use Seconds. A transition replays the frozen child's own time.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool UseFrameTime { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? RevealedSpan { get; init; }
    // Shape the complete string first. Only the UTF-16 range below is visible.
    public int Start { get; init; }
    public int Length { get; init; } = Value.Length;
    // For a single centred caption the host already measured the line
    // when sizing its button. Keep this advance separate from glyph ink.
    public double? CaptionAdvance { get; init; }
    // Display formatting rounds advances before the logical stage is projected.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double DisplayScale { get; init; }
    // Logical origin of the containing ink layer, before filter padding.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double ViewportTop { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double ViewportLeft { get; init; }
    public double LineHeight { get; init; } = 100;
    public double Indent { get; init; }
    public double Left { get; init; }
    public double Right { get; init; }
}

// The preceding target is bound as Source. Other samplers use project
// texture keys. The backend resolves a program by key and entry point.
public readonly record struct Uniform(string Name, ImmutableArray<double> Values);
public readonly record struct TextureBinding(string Name, Asset Texture);
// Supplied at resource publication only. Draw commands carry opaque keys,
// never the project graph, scripts, or API-specific binaries.
public sealed record EffectKernel(Asset Key, string Origin, string Code, int Slots)
{
    public const string Entry = "kne.graph.1";
}
public sealed record ApplyProgram(Asset Program, string EntryPoint, string Source,
    ImmutableArray<TextureBinding> Textures, ImmutableArray<Uniform> Parameters, bool UsesTime) : Paint;
public readonly record struct Draw(Rect Bounds, Rect Clip, Paint Paint,
    double Opacity = 1, BlendMode Blend = BlendMode.SourceOver, string Layer = "scene")
{
    // Adjacent commands for one script screen are composited together.
    // Opacity belongs to the individual primitive, not to that group.
    public double GroupOpacity { get; init; } = 1;

    public (double U, double V)? Hit(Projection projection, double pixelX, double pixelY)
    {
        var (x, y) = projection.Logical(pixelX, pixelY);
        if (Opacity * GroupOpacity <= 0 || Bounds.Width <= 0 || Bounds.Height <= 0 ||
            x < Clip.X || y < Clip.Y || x >= Clip.X + Clip.Width || y >= Clip.Y + Clip.Height) return null;
        double dx = x - Bounds.X - Bounds.Width / 2, dy = y - Bounds.Y - Bounds.Height / 2;
        if (Paint is Image { Angle: not 0 } image)
        {
            var (sin, cos) = Math.SinCos(image.Angle * (Math.PI / 180));
            (dx, dy) = (dx * cos + dy * sin, dy * cos - dx * sin);
        }
        double u = dx / Bounds.Width + .5, v = dy / Bounds.Height + .5;
        return u is >= 0 and < 1 && v is >= 0 and < 1 ? (u, v) : null;
    }
}

public readonly record struct Projection(double Left, double Top, double ScaleX, double ScaleY)
{
    // When a filter samples a source rendered at another DPI, glyph
    // hinting belongs to that source grid, not the output viewport.
    public double? SourceScale { get; init; }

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
    public FrameTransition? Transition { get; init; }

    // Only on a binding change or device recovery. A frozen child may
    // use an earlier texture revision absent from the current plan.
    public ImmutableArray<TextureRequest> ReplayTextures()
    {
        if (Transition == null) return Plan.Textures;
        var requests = new Dictionary<Asset,TextureRequest>();
        var seen = new HashSet<DrawingFrame>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<DrawingFrame>();
        pending.Push(this);
        while (pending.TryPop(out var part))
        {
            if (!seen.Add(part)) continue;
            if (part.Id.Session != Id.Session || part.Id.Surface != Id.Surface || part.Plan.Project != Plan.Project)
                throw new InvalidDataException("Stale transition picture");
            if (part.Transition?.Back?.Picture is {} back) pending.Push(back);
            if (part.Transition?.Front?.Picture is {} front) pending.Push(front);
            if (part.Transition != null && !ReferenceEquals(this,part)) continue;
            foreach (var request in part.Plan.Textures)
                if (!requests.TryAdd(request.Key,request) && requests[request.Key] != request)
                    throw new InvalidDataException("Conflicting replay texture: " + request.Key.Id);
        }
        return [..requests.Values];
    }

    public required int Width { get; init; }
    public required int Height { get; init; }
    public ImmutableArray<Draw> Commands => Plan.Commands;
    public DrawingFrame WithCommands(ImmutableArray<Draw> commands) => this with { Plan = Plan.WithCommands(commands) };
}

// A receiver sees no session, file paths, native handles or callback into the game.
public interface IDrawingTarget
{
    void Present(DrawingFrame frame);

    // A window can outlive its presenting session. Release only this
    // surface's frozen pictures, even when no closing frame is submitted.
    void ReleaseTransition(long surface) { }
}
