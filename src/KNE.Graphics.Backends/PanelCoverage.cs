// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using SkiaSharp;

namespace KNE.Graphics.Backends;

// Only the corners vary in both dimensions. Store two small coverage
// patches with one stretchable row and column. Up to 64 pairs of
// 69 x 69 RGBA images cost less than 2.33 MiB of raw pixels.
internal sealed class PanelCoverage : IDisposable
{
    private readonly record struct Key(SKRect Local, float Radius, float Stroke, int Side, uint Edge, uint Fill);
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
        var key = new Key(local,radius,stroke,side,edge,fill);
        if (!entries.TryGetValue(key,out var pair))
        {
            if (entries.Count == 64) Clear();
            entries.Add(key,pair = Build(local,radius,stroke,side,edge,fill));
        }
        canvas.ResetMatrix();
        var center = new SKRectI(pad,pad,pad+1,pad+1);
        paint.Color = SKColors.White;
        canvas.DrawImageNinePatch(pair.Ring,center,dest,SKFilterMode.Nearest,paint);
        canvas.DrawImageNinePatch(pair.Fill,center,dest,SKFilterMode.Nearest,paint);
        return true;
    }

    private static Pair Build(SKRect bounds, double radius, double thickness, int side, uint edge, uint interior)
    {
        var (ring, fill) = PanelGrid.Rasterize(bounds.Left,bounds.Top,bounds.Right,bounds.Bottom,radius,thickness,side);
        SKImage Mask(byte[] bytes, uint argb)
        {
            // Apply coverage to premultiplied bytes directly. Quantising
            // coverage to A8 before tinting rounds translucent edges twice.
            var c = new SKColor(argb);
            int Premul(byte value) => (value*c.Alpha+127)/255;
            int red = Premul(c.Red), green = Premul(c.Green), blue = Premul(c.Blue);
            var pixels = new byte[bytes.Length*4];
            for (int i=0;i<bytes.Length;i++)
            {
                int n = bytes[i];
                pixels[4*i] = (byte)((red*n+32)/64);
                pixels[4*i+1] = (byte)((green*n+32)/64);
                pixels[4*i+2] = (byte)((blue*n+32)/64);
                pixels[4*i+3] = (byte)((c.Alpha*n+32)/64);
            }
            return SKImage.FromPixelCopy(new SKImageInfo(side,side,SKColorType.Rgba8888,SKAlphaType.Premul),pixels);
        }
        var image = Mask(ring,edge);
        try { return new(image,Mask(fill,interior)); }
        catch { image.Dispose(); throw; }
    }

    private void Clear()
    {
        foreach (var pair in entries.Values) pair.Dispose();
        entries.Clear();
    }

    public void Dispose() => Clear();
}
