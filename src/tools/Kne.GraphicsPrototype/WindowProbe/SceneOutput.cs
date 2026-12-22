// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Numerics;
using Kne.GraphicsPrototype.Drawing;

namespace Kne.GraphicsPrototype.WindowProbe;

internal interface ISceneOutput : IDrawingTarget, IDisposable
{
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
        static int Edge(double x, uint max) => (int)Math.Clamp(Math.Ceiling(x - .5), 0, max);
        var bounds = p.Pixels(draw.Bounds);
        var clip = p.Pixels(draw.Clip);
        int x = Edge(clip.X, width), y = Edge(clip.Y, height);
        int w = Edge(clip.X + clip.Width, width) - x, h = Edge(clip.Y + clip.Height, height) - y;
        if (w <= 0 || h <= 0 || bounds.Width <= 0 || bounds.Height <= 0) return false;
        var data = new QuadParams { Bounds = new((float)bounds.X, (float)bounds.Y, (float)bounds.Width, (float)bounds.Height) };
        Asset? texture = null;
        switch (draw.Paint)
        {
            case Rectangle r:
                data.Fill = ColorOf(r.Argb);
                data.Stroke = ColorOf(r.Stroke);
                data.Style = new((float)(r.Radius * p.ScaleX), (float)(r.Thickness * p.ScaleX), 0, 0);
                break;
            case Image picture:
                texture = picture.Texture;
                data.Style.Z = 1;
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

internal sealed record Pixels(uint Width, uint Height, byte[] Rgba);
