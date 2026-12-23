// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using SkiaSharp;

namespace KNE.Graphics.Backends;

// Only the corners vary in both dimensions. Store two small coverage
// masks, independent of colour, with one stretchable row and column.
// The render thread owns at most 64 pairs of 69 x 69 A8 images.
internal sealed class PanelCoverage : IDisposable
{
    private readonly record struct Key(SKRect Local, float Radius, float Stroke, int Side);
    private sealed record Pair(SKImage Ring, SKImage Fill) : IDisposable
    {
        public void Dispose() { Ring.Dispose(); Fill.Dispose(); }
    }

    private readonly Dictionary<Key,Pair> entries = [];

    public bool TryDraw(SKCanvas canvas, SKRect bounds, float radius, float stroke, uint edge, uint fill, SKPaint paint)
    {
        if (!(radius > stroke && radius <= 32)) return false;
        int pad = (int)Math.Ceiling(radius) + 2;
        int side = 2*pad+1;
        if (bounds.Width < side || bounds.Height < side) return false;
        var dest = new SKRect(MathF.Floor(bounds.Left),MathF.Floor(bounds.Top),
            MathF.Ceiling(bounds.Right),MathF.Ceiling(bounds.Bottom));
        var local = new SKRect(bounds.Left-dest.Left,bounds.Top-dest.Top,
            side+(bounds.Right-dest.Right),side+(bounds.Bottom-dest.Bottom));
        var key = new Key(local,radius,stroke,side);
        if (!entries.TryGetValue(key,out var pair))
        {
            if (entries.Count == 64) Clear();
            entries.Add(key,pair = Build(local,radius,stroke,side));
        }
        canvas.ResetMatrix();
        var center = new SKRectI(pad,pad,pad+1,pad+1);
        paint.Color = new(edge);
        canvas.DrawImageNinePatch(pair.Ring,center,dest,SKFilterMode.Nearest,paint);
        paint.Color = new(fill);
        canvas.DrawImageNinePatch(pair.Fill,center,dest,SKFilterMode.Nearest,paint);
        return true;
    }

    private static Pair Build(SKRect bounds, double radius, double thickness, int side)
    {
        var (ring, fill) = PanelGrid.Rasterize(bounds.Left,bounds.Top,bounds.Right,bounds.Bottom,radius,thickness,side);
        SKImage Mask(byte[] bytes)
        {
            for (int i=0;i<bytes.Length;i++)
                bytes[i] = (byte)((bytes[i]*255+32)/64);
            return SKImage.FromPixelCopy(new SKImageInfo(side,side,SKColorType.Alpha8,SKAlphaType.Premul),bytes);
        }
        var image = Mask(ring);
        try { return new(image,Mask(fill)); }
        catch { image.Dispose(); throw; }
    }

    private void Clear()
    {
        foreach (var pair in entries.Values) pair.Dispose();
        entries.Clear();
    }

    public void Dispose() => Clear();
}
