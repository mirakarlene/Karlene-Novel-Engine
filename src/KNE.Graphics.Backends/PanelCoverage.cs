// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using SkiaSharp;

namespace KNE.Graphics.Backends;

// Only the corners vary in both dimensions. Store two small coverage
// patches with one stretchable row and column. Up to 64 pairs of
// 69 x 69 RGBA images cost less than 2.33 MiB of raw pixels.
internal sealed class PanelCoverage : IDisposable
{
    private readonly record struct Key(SKRect Local, float Radius, float Stroke, int Side, float? InnerRadius, SKRectI? Clip, uint Edge, uint Fill);
    private sealed record Pair(SKImage Ring, SKImage Fill) : IDisposable
    {
        public void Dispose() { Ring.Dispose(); Fill.Dispose(); }
    }

    private readonly Dictionary<Key,Pair> entries = [];

    public bool TryDraw(SKCanvas canvas, SKRect bounds, float radius, float stroke, uint edge, uint fill, SKPaint paint, float? innerRadius = null, SKRect? clip = null)
    {
        float reach = Math.Max(radius, stroke + (innerRadius ?? 0));
        if (!(radius > stroke && reach <= 32)) return false;
        // One guard texel accommodates the fractional device origin.
        // Another would exclude short, scaled footer controls.
        int pad = (int)Math.Ceiling(reach) + 1;
        int side = 2*pad+1;
        if (bounds.Width < side || bounds.Height < side) return false;
        var dest = new SKRect(MathF.Floor(bounds.Left),MathF.Floor(bounds.Top),
            MathF.Ceiling(bounds.Right),MathF.Ceiling(bounds.Bottom));
        var local = new SKRect(bounds.Left-dest.Left,bounds.Top-dest.Top,
            side+(bounds.Right-dest.Right),side+(bounds.Bottom-dest.Bottom));
        // A viewport crops the composited control, so its coverage is
        // independent of the rounded contour's own antialiasing.
        // A clip cutting through the stretched centre needs a canvas clip.
        SKRectI? viewport = null;
        if (clip is { } r)
        {
            float l = Math.Max(0, r.Left-dest.Left), t = Math.Max(0, r.Top-dest.Top);
            float right = Math.Max(0, dest.Right-r.Right), bottom = Math.Max(0, dest.Bottom-r.Bottom);
            if (Math.Max(Math.Max(l,t), Math.Max(right,bottom)) > pad) return false;
            viewport = new((int)(l*8), (int)(t*8), side*8-(int)(right*8), side*8-(int)(bottom*8));
        }
        var key = new Key(local,radius,stroke,side,innerRadius,viewport,edge,fill);
        if (!entries.TryGetValue(key,out var pair))
        {
            if (entries.Count == 64) Clear();
            entries.Add(key,pair = Build(local,radius,stroke,side,innerRadius,viewport,edge,fill));
        }
        canvas.ResetMatrix();
        var center = new SKRectI(pad,pad,pad+1,pad+1);
        paint.Color = SKColors.White;
        canvas.DrawImageNinePatch(pair.Ring,center,dest,SKFilterMode.Nearest,paint);
        canvas.DrawImageNinePatch(pair.Fill,center,dest,SKFilterMode.Nearest,paint);
        return true;
    }

    private static Pair Build(SKRect bounds, double radius, double thickness, int side, float? innerRadius, SKRectI? clip, uint edge, uint interior)
    {
        var (ring, fill) = PanelGrid.Rasterize(bounds.Left,bounds.Top,bounds.Right,bounds.Bottom,radius,thickness,side,innerRadius);
        static byte[] Mask(byte[] bytes, uint argb)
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
                byte Channel(int value) => (byte)((value*n+32)/64);
                pixels[4*i] = Channel(red);
                pixels[4*i+1] = Channel(green);
                pixels[4*i+2] = Channel(blue);
                pixels[4*i+3] = Channel(c.Alpha);
            }
            return pixels;
        }
        var border = Mask(ring,edge);
        var background = Mask(fill,interior);
        if (clip is { } v)
        {
            // Apply the viewport to the result of source-over. Multiplying
            // each input first lets the border leak through the interior.
            for (int i = 0; i < ring.Length; i++)
            {
                int x = i % side * 8, y = i / side * 8;
                int area = Math.Max(0, Math.Min(v.Right,x+8)-Math.Max(v.Left,x))
                         * Math.Max(0, Math.Min(v.Bottom,y+8)-Math.Max(v.Top,y));
                if (area == 64) continue;
                int inverse = 255 - background[4*i+3];
                for (int k = 4*i; k < 4*i+4; k++)
                {
                    int value = background[k] + (border[k]*inverse+127)/255;
                    background[k] = (byte)((value*area+32)/64);
                    border[k] = 0;
                }
            }
        }
        var info = new SKImageInfo(side,side,SKColorType.Rgba8888,SKAlphaType.Premul);
        var image = SKImage.FromPixelCopy(info,border);
        try { return new(image,SKImage.FromPixelCopy(info,background)); }
        catch { image.Dispose(); throw; }
    }

    private void Clear()
    {
        foreach (var pair in entries.Values) pair.Dispose();
        entries.Clear();
    }

    public void Dispose() => Clear();
}
