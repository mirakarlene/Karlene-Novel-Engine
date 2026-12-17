// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Numerics;
using SkiaSharp;

namespace KNE;

internal interface IGameLayerRenderer : IDisposable
{
    GraphicsPixels Render(GraphicsFrame frame, int samples, long budget);
    void ReleaseIdleSurface();
}

internal sealed class SkiaLayerRenderer : IGameLayerRenderer
{
    private readonly SilkLayerContext? context;
    private readonly GRContext? gpu;
    private readonly Dictionary<GraphicsTexture, SKImage> images = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<GraphicsTexture> frameTextures = new(ReferenceEqualityComparer.Instance);
    private readonly SKPaint paint = new();
    private byte[]? readback;
    private int readbackSize;
    private bool disposed;
    private SKSurface? surface;
    private (int Width, int Height, int Samples) surfaceSize;

    internal SkiaLayerRenderer(bool openGl, StartupTrace? trace = null)
    {
        if (!openGl) return;
        using (trace?.Stage("Silk.NET · создание контекста OpenGL"))
            context = new SilkLayerContext();
        try
        {
            using var interop = trace?.Stage("SkiaSharp · привязка к OpenGL");
            using var api = GRGlInterface.Create(context.GetProcAddress)
                ?? throw new InvalidOperationException("SkiaSharp не смог загрузить интерфейс OpenGL.");
            gpu = GRContext.CreateGl(api) ?? throw new InvalidOperationException("SkiaSharp не смог создать контекст OpenGL.");
        }
        catch { context.Dispose(); throw; }
    }

    public unsafe GraphicsPixels Render(GraphicsFrame frame, int samples, long budget)
    {
        NativeGraphicsRenderer.Validate(frame, samples);
        if (gpu == null && samples != 0) throw new NotSupportedException("Режим CPU SkiaSharp не поддерживает MSAA.");
        var watch = Stopwatch.StartNew();
        context?.Activate();
        var info = new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        long allocated = (long)info.BytesSize * (1 + samples);
        if (allocated > budget) throw new InvalidOperationException("Слой SkiaSharp превышает лимит кэша.");
        if (gpu != null && samples > gpu.GetMaxSurfaceSampleCount(info.ColorType))
            throw new NotSupportedException("OpenGL SkiaSharp не поддерживает выбранный уровень MSAA.");
        if (gpu != null && budget != long.MaxValue) gpu.SetResourceCacheLimit(budget);
        allocated = PrepareImages(frame, allocated, budget);
        var size = (frame.Width, frame.Height, samples);
        if (surface == null || size != surfaceSize)
        {
            surface?.Dispose();
            surface = null;
            surface = (gpu == null ? SKSurface.Create(info) : SKSurface.Create(gpu, false, info, samples, GRSurfaceOrigin.TopLeft))
                ?? throw new InvalidOperationException("Не удалось выделить поверхность SkiaSharp.");
            surfaceSize = size;
        }
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        foreach (var sprite in frame.Sprites)
        {
            paint.Color = SKColors.White.WithAlpha(Opacity(sprite.Opacity));
            var bounds = sprite.Bounds;
            canvas.DrawImage(images[sprite.Texture], new SKRect((float)bounds.Left, (float)bounds.Top, (float)bounds.Right, (float)bounds.Bottom),
                new SKSamplingOptions(SKFilterMode.Linear), paint);
        }

        int draws = frame.Sprites.Count;
        if (frame.Geometry is { Count: > 0 } geometry)
        {
            var positions = new SKPoint[geometry.Count];
            var colors = new SKColor[geometry.Count];
            for (int i = 0; i < geometry.Count; i++)
            {
                var vertex = geometry[i];
                positions[i] = new SKPoint(vertex.Position.X, vertex.Position.Y);
                var color = LayerVertexColor.Straight(vertex.Color);
                colors[i] = new SKColor(Opacity(color.X), Opacity(color.Y), Opacity(color.Z), Opacity(color.W));
            }
            using var triangles = SKVertices.CreateCopy(SKVertexMode.Triangles, positions, null, colors);
            paint.Color = SKColors.White;
            // The vertex colors are the destination in Skia's paint/vertex blend.
            canvas.DrawVertices(triangles, SKBlendMode.Dst, paint);
            draws++;
        }

        Volatile.Write(ref readbackSize, info.BytesSize);
        var pixels = Interlocked.Exchange(ref readback, null);
        if (pixels?.Length != info.BytesSize) pixels = GC.AllocateUninitializedArray<byte>(info.BytesSize);
        try
        {
            fixed (byte* destination = pixels)
                if (!surface.ReadPixels(info, (nint)destination, info.RowBytes, 0, 0))
                    throw new InvalidOperationException("Не удалось прочитать пиксели SkiaSharp.");
            return new(frame.Width, frame.Height, pixels, gpu == null ? "SkiaSharp · CPU" : "Silk.NET + SkiaSharp · OpenGL",
                draws, gpu == null ? 0 : allocated, watch.Elapsed.TotalMilliseconds, samples, ReturnReadback);
        }
        catch { ReturnReadback(pixels); throw; }
    }

    private void ReturnReadback(byte[] pixels)
    {
        // The dispatcher may still hold the previous frame during a resize or close.
        // Retain at most one exact-sized buffer, owned by this renderer's lifetime.
        if (pixels.Length != Volatile.Read(ref readbackSize) || Volatile.Read(ref disposed)) return;
        Interlocked.CompareExchange(ref readback, pixels, null);
        if (pixels.Length != Volatile.Read(ref readbackSize) || Volatile.Read(ref disposed))
            Interlocked.CompareExchange(ref readback, null, pixels);
    }

    private long PrepareImages(GraphicsFrame frame, long allocated, long budget)
    {
        try
        {
            foreach (var sprite in frame.Sprites)
            {
                var texture = sprite.Texture;
                if (frameTextures.Add(texture)) allocated += (long)texture.Width * texture.Height * 4;
            }
            if (allocated > budget) throw new InvalidOperationException("Слой SkiaSharp превышает лимит кэша.");

            // Reuse immutable texture snapshots so Skia can retain their OpenGL uploads.
            // Retire textures outside this frame before preparing its replacements.
            foreach (var (texture, image) in images)
            {
                if (frameTextures.Contains(texture)) continue;
                image.Dispose();
                images.Remove(texture);
            }
            foreach (var texture in frameTextures)
            {
                if (images.ContainsKey(texture)) continue;
                var info = new SKImageInfo(texture.Width, texture.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                images.Add(texture, SKImage.FromPixelCopy(info, texture.Pixels, info.RowBytes)
                    ?? throw new InvalidOperationException("Не удалось подготовить текстуру SkiaSharp."));
            }
            return allocated;
        }
        finally { frameTextures.Clear(); }
    }

    private static byte Opacity(float value) => (byte)MathF.Round(Math.Clamp(value, 0, 1) * 255);

    public void ReleaseIdleSurface()
    {
        Volatile.Write(ref readbackSize, 0);
        Interlocked.Exchange(ref readback, null);
        context?.Activate();
        surface?.Dispose();
        surface = null;
        gpu?.PurgeResources();
    }

    public void Dispose()
    {
        Volatile.Write(ref disposed, true);
        Interlocked.Exchange(ref readback, null);
        try
        {
            if (gpu != null && !context!.TryActivate()) gpu.AbandonContext(false);
            foreach (var image in images.Values) image.Dispose();
            images.Clear();
            paint.Dispose();
            surface?.Dispose();
            gpu?.Dispose();
        }
        finally { context?.Dispose(); }
    }
}

internal static class LayerVertexColor
{
    internal static Vector4 Straight(Vector4 premultiplied) => premultiplied.W <= 0
        ? Vector4.Zero
        : new Vector4(premultiplied.X / premultiplied.W, premultiplied.Y / premultiplied.W, premultiplied.Z / premultiplied.W, premultiplied.W);
}
