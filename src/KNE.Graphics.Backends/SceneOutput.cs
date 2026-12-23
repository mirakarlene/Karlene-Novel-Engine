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

// The same projected quad drives both pipelines. Scissor edges include a
// pixel iff its center is inside the half-open clip in top-left coordinates.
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
