// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Numerics;
using KNE.Graphics.Abstractions;

namespace KNE.Graphics.Backends;

internal interface IOutput : IDisposable
{
    void Show(bool red);
    void TestSkia();
}

// Null selects the historical timing for this backend (eager Vulkan, lazy GL).
// Explicit policies and intrusive samples are reserved for the cost probes.
internal sealed record SurfaceRequest(int Width, int Height, bool Scene = true, bool Validation = false,
    bool Readback = false, float White = 1, bool SampleColor = false, uint PreferredImages = 0, int Samples = 0,
    bool EnableColorSpace = false, bool DeferredProgram = false, bool? DeferredText = null, bool ForceTarget = false, Action<string, ulong?>? Sample = null, MemoryLimits? Limits = null, bool ExactSize = false, bool VSync = true)
{
    internal void Validate()
    {
        if (Width <= 0 || Height <= 0 || White < 1 || !float.IsFinite(White) || Samples < 0)
            throw new ArgumentOutOfRangeException(nameof(SurfaceRequest));
    }
}

internal sealed record SurfaceInfo(OutputMode Api, string Adapter, int Width, int Height, string Format,
    int Images, int Samples, string Sync, string Intermediate, int Slots);

internal sealed record ShaderPair(byte[] Vertex, byte[] Fragment)
{
    public bool Controls { get; init; }
}

internal interface ISceneOutput : IDrawingTarget, IDisposable
{
    SurfaceInfo Info { get; }
    DeviceResources Resources { get; }
    void IDrawingTarget.ReleaseTransition(long surface) => Resources.ClearPictures(surface);
    void Replace(IReadOnlyList<TextureRequest> requests, IReadOnlyDictionary<Asset, Pixels> decoded, CancellationToken token);
    bool RefreshPending { get; }
    void Initialize(IReadOnlyDictionary<Asset, Pixels> assets, ShaderPair shaders);
    void Rebuild(int width, int height, OutputLoss loss);
    GpuSamples? Timing { get; init; }
    void Drain();
    Action<byte[]>? Capture { get; set; }
    (long Wait, long Acquire, long Submit, long Present) LastTicks { get; }
}

// The same projected quad drives both pipelines. Ordinary scissors test
// pixel centres. ProjectEdges expands only the affected scene primitives.
internal readonly record struct SceneQuad(int X, int Y, int Width, int Height, Asset? Texture, QuadParams Data)
{
    internal static bool Project(Draw draw, Projection p, uint width, uint height, Action<Draw, Projection>? text,
        out SceneQuad quad)
    {
        quad = default;
        if (draw.Blend != BlendMode.SourceOver || draw.GroupOpacity != 1)
            throw new NotSupportedException("Grouped screens need a composition layer");
        if (draw.Opacity == 0) return false;
        var bounds = p.Pixels(draw.Bounds);
        // Preserve centre-based scissors for logical clips and rotations.
        // Axis-aligned scene images need the entire pixel envelope when
        // either the viewport or a sprite edge cuts through a pixel.
        var clip = p.Pixels(draw.Clip);
        static bool Fractional(Rect r) => r.X != Math.Round(r.X) || r.Y != Math.Round(r.Y) ||
            r.X+r.Width != Math.Round(r.X+r.Width) || r.Y+r.Height != Math.Round(r.Y+r.Height);
        bool backdrop = draw is { Layer: "base", Paint: Rectangle { Radius: 0, Thickness: 0 } };
        if ((backdrop || draw is { Layer: "theme" or "background" or "sprite", Paint: Image { Angle: 0 } } or { Layer: "pattern", Paint: Pattern }) &&
            draw.Clip == new Rect(0,0,1280,720) && (Fractional(bounds) || Fractional(clip)))
            return ProjectEdges(draw,bounds,clip,width,height,out quad);

        var (x, y, w, h) = p.Scissor(draw.Clip, checked((int)width), checked((int)height));
        if (w <= 0 || h <= 0 || bounds.Width <= 0 || bounds.Height <= 0) return false;
        var data = new QuadParams { Bounds = new((float)bounds.X, (float)bounds.Y, (float)bounds.Width, (float)bounds.Height) };
        Asset? texture = null;
        switch (draw.Paint)
        {
            case Rectangle r:
                data.Fill = ColorOf(r.Argb) * (float)draw.Opacity;
                data.Stroke = ColorOf(r.Stroke) * (float)draw.Opacity;
                data.Style = new((float)(r.Radius * p.ScaleX), (float)(r.Thickness * p.ScaleX), 0, 0);
                break;
            case Image picture:
                texture = picture.Texture;
                data.Style = new((float)((picture.Angle % 360) * Math.PI / 180), 0, 1, (float)draw.Opacity);
                break;
            case Pattern pattern:
                data.Fill = ColorOf(pattern.Argb) * (float)draw.Opacity;
                data.Style = new((float)pattern.Phase, (float)pattern.Amplitude, pattern.Kind switch
                {
                    PatternKind.Waves => 5, PatternKind.Dots => 6, PatternKind.Grid => 7,
                    _ => throw new NotSupportedException("Backdrop kind")
                }, 0);
                break;
            case Text when text != null:
                text(draw, p);
                return false;
            default: throw new NotSupportedException(draw.Paint.GetType().Name);
        }
        quad = new(x, y, w, h, texture, data);
        return true;
    }

    private static bool ProjectEdges(Draw draw, Rect bounds, Rect clip, uint width, uint height, out SceneQuad quad)
    {
        quad = default;
        int x = (int)Math.Clamp(Math.Floor(Math.Max(bounds.X,clip.X)),0,width);
        int y = (int)Math.Clamp(Math.Floor(Math.Max(bounds.Y,clip.Y)),0,height);
        int right = (int)Math.Clamp(Math.Ceiling(Math.Min(bounds.X+bounds.Width,clip.X+clip.Width)),0,width);
        int bottom = (int)Math.Clamp(Math.Ceiling(Math.Min(bounds.Y+bounds.Height,clip.Y+clip.Height)),0,height);
        if (right <= x || bottom <= y || bounds.Width <= 0 || bounds.Height <= 0) return false;
        // Snap device coordinates to sixteenths before selecting the
        // first covered sample of the eight-by-eight coverage grid.
        static float Snap(double x) => (float)(Math.Ceiling(Math.Floor(x*16+.5)*.5)*.125);
        // A camera zoom can push the background outside GameStage. Its
        // image edge then no longer coincides with the stage clip. Keep
        // sprite clipping independent of the background transform.
        bool overscan = draw.Layer is "base" or "background" &&
            bounds.Width > clip.Width && bounds.Height > clip.Height;
        var data = new QuadParams
        {
            Bounds = new(x,y,right-x,bottom-y),
            Stroke = new(Snap(clip.X),Snap(clip.Y),Snap(clip.X+clip.Width),Snap(clip.Y+clip.Height)),
            Style = new(overscan ? 1 : 0,0,draw.Paint is Image ? 8 : 9,(float)draw.Opacity)
        };
        if (data.Stroke.Z <= data.Stroke.X || data.Stroke.W <= data.Stroke.Y) return false;
        if (draw.Paint is Pattern pattern)
        {
            data.Style = new((float)pattern.Phase,(float)pattern.Amplitude,5+(int)pattern.Kind,1);
            data.Fill = ColorOf(pattern.Argb)*(float)draw.Opacity;
        }
        else data.Fill = draw.Paint is Rectangle solid ? ColorOf(solid.Argb) :
            new((float)bounds.X,(float)bounds.Y,(float)bounds.Width,(float)bounds.Height);
        quad = new(x,y,right-x,bottom-y,(draw.Paint as Image)?.Texture,data);
        return true;
    }

    private static Vector4 ColorOf(uint argb)
    {
        float a = (argb >> 24) / 255f;
        return new((argb >> 16 & 255) * a / 255, (argb >> 8 & 255) * a / 255, (argb & 255) * a / 255, a);
    }
}

// Matches the Vulkan push constant block and the GL uniform fields.
internal struct QuadParams
{
    public Vector4 Bounds, Fill, Stroke, Style;
    public Vector2 Viewport;
}

internal sealed record Pixels(uint Width, uint Height, byte[] Rgba)
{
    internal TextureRequest? Source { get; init; }
}
