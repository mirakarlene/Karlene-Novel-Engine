// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using KNE.Graphics.Abstractions;
using SkiaSharp;

namespace KNE.Graphics.Typography;

public sealed partial class TextEngine
{
    // One scratch pair per text engine, used only by its drawing thread.
    // The blob already owns glyph geometry. A cache hit needs no SKFont.
    private SKPaint? clusterInk;
    private SKFont? clusterFont;

    private SKFont ClusterFont(string file, float size)
    {
        var face = Font(file).Typeface;
        var font = clusterFont ??= new SKFont(face, size) { Subpixel = true, Edging = SKFontEdging.Antialias };
        font.Typeface = face;
        font.Size = size;
        return font;
    }

    // Keep exception-safe canvas restoration without allocating a managed
    // SKAutoCanvasRestore for each cluster of every animated run.
    private readonly ref struct SavedCanvas(SKCanvas canvas)
    {
        private readonly int count = canvas.Save();
        public void Dispose() => canvas.RestoreToCount(count);
    }

    // Use the already shaped clusters, including ligatures and combining marks.
    // The blob cache owns only glyph geometry. Animation never creates a new
    // layout or blob for another phase of the same cached cluster.
    private void PaintClusters(SKCanvas canvas, Rect bounds, Text text, Placed run, TextSpan? span,
        int start, int end, float x, float y, SKPaint paint, double seconds)
    {
        var part = run.Part;
        var shape = part.Shape;
        var key = shape.Key;
        var glyphs = shape.Glyphs;
        var decoration = span?.Decoration;
        var motion = decoration?.Normal == true ? null : text.Motion;
        var spoiler = text.RevealedSpan == span?.Start ? null : decoration?.Spoiler;
        var original = paint.Color;
        float em = (float)key.Size;
        double cycles = seconds * (motion?.Speed ?? 0);
        bool finished = motion is { Loop:false } && cycles >= 1;
        double phase = cycles - Math.Floor(cycles), t = 2*Math.PI*phase;
        var ink = clusterInk ??= new SKPaint();
        ink.Reset();
        ink.IsAntialias = true;
        double cursor = 0;
        for (int i = 0; i < glyphs.Length;)
        {
            int first = i;
            var g = glyphs[i];
            double left = cursor;
            do { cursor += Step(part,i++); } while (i < glyphs.Length && glyphs[i].Index == g.Index);
            if (g.Index < start || g.End > end) continue;
            var id = new Ink(shape,part.Spacing,g.Index,g.End);
            if (!animated.TryGetValue(id,out var blob))
            {
                var ids = new ushort[i-first];
                var offsets = new SKPoint[ids.Length];
                double dx = 0;
                for (int j = first; j < i; j++)
                {
                    ids[j-first] = glyphs[j].Id;
                    offsets[j-first] = new((float)(dx+glyphs[j].Dx),(float)-glyphs[j].Dy);
                    dx += Step(part,j);
                }
                using var builder = new SKTextBlobBuilder();
                builder.AddPositionedRun(ids,ClusterFont(key.File,em),offsets);
                if (animated.Count >= 1024) ClearAnimated();
                animated.Add(id,blob = builder.Build() ?? throw new InvalidDataException("Glyph cluster"));
            }

            int n = part.Start + g.Index;
            double a = t + n*.7, wave = Math.Sin(a);
            float width = (float)(cursor-left), px = x+(float)left, cx = px+width/2, cy = y-em*.35f;
            float rotation = (float)(decoration?.Rotation ?? 0), sx = (float)(decoration?.Scale ?? 1), sy = sx;
            float blur = 0, tx = 0, ty = 0;
            ink.Color = original;
            bool mask = spoiler == "garble";
            var kind = finished && motion?.Kind != "dissolve" ? null : motion?.Kind;
            switch (kind)
            {
                case "shake": tx=(float)Math.Sin(t*19+n*13)*2.5f; ty=(float)Math.Cos(t*23+n*7)*2.5f; break;
                case "wave": ty=(float)wave*7; break;
                case "sway": rotation+=(float)wave*12; break;
                case "bounce": ty=-(float)Math.Abs(wave)*12; break;
                case "float": tx=(float)Math.Sin(t*.5+n)*2; ty=(float)Math.Sin(t*(1+n%3*.2)+n)*5; break;
                case "explode":
                    float spread = (float)Math.Pow(Math.Sin(t/2),4);
                    tx=(float)(cx-bounds.X-bounds.Width/2)*spread*.7f; ty=(n%2 == 0 ? -35 : 35)*spread; break;
                case "pulse": sx *= 1+(float)Math.Sin(t)*.16f; sy=sx; break;
                case "spin": rotation+=(float)phase*360; break;
                case "squash": sx*=1+(float)wave*.25f; sy*=1-(float)wave*.25f; break;
                case "glitch":
                    double jitter = Math.Sin(Math.Floor(phase*30)*71+n*17);
                    tx=(float)Math.Round(jitter*5); ty=(float)Math.Round(Math.Cos(jitter*4)*2); break;
                case "blur": blur=(float)(1+(Math.Sin(t)+1)*2.5); break;
                case "dissolve": ink.Color=original.WithAlpha(finished ? (byte)0 : (byte)(original.Alpha*(1-phase))); break;
                case "scramble": mask |= phase < .7 && !part.Gap; break;
                case "rainbow" when decoration?.ExplicitColor != true:
                    ink.Color=SKColor.FromHsv((float)((phase+n*.075)%1*360),100,100,original.Alpha); break;
                case "color_cycle" when decoration?.ExplicitColor != true:
                    var one = new SKColor(motion!.First);
                    var two = new SKColor(motion.Second);
                    byte Mix(byte b,byte c) => (byte)Math.Round(b+(c-b)*(Math.Sin(t)+1)/2);
                    ink.Color=new(Mix(one.Red,two.Red),Mix(one.Green,two.Green),Mix(one.Blue,two.Blue),Mix(one.Alpha,two.Alpha)); break;
                case "drip" when !part.Gap:
                    double drop = (phase+n*.17)%1;
                    ink.Color=original.WithAlpha((byte)(original.Alpha*(1-drop)));
                    canvas.DrawCircle(cx,y+(float)drop*25,em*.07f,ink);
                    ink.Color=original;
                    break;
            }
            if (spoiler == "dark")
            {
                ink.Color = SKColors.Black;
                canvas.DrawRect(px,y-em,width,em*1.2f,ink);
                continue;
            }
            if (spoiler == "blur") blur=5;
            using var save = new SavedCanvas(canvas);
            canvas.Translate(cx+tx,cy+ty);
            canvas.RotateDegrees(rotation);
            canvas.Scale(sx,sy);
            canvas.Translate(-cx,-cy);
            var color = ink.Color;
            if (decoration is { Shadow:true } or { Glow:true } || kind == "glitch")
            {
                float offset = kind == "glitch" ? (n%2 == 0 ? 3 : -3) : 2;
                ink.Color = decoration?.Glow == true ? color : SKColors.Black.WithAlpha(color.Alpha);
                using var shade = SKMaskFilter.CreateBlur(SKBlurStyle.Normal,decoration?.Glow == true ? 3 : 1);
                ink.MaskFilter = shade;
                canvas.DrawText(blob,px+offset,y+2,ink);
                ink.MaskFilter=null;
                ink.Color=color;
            }
            if (decoration?.Outline == true)
            {
                ink.Style=SKPaintStyle.Stroke;
                ink.StrokeWidth=2;
                ink.Color=SKColors.Black.WithAlpha(color.Alpha);
                canvas.DrawText(blob,px,y,ink);
                ink.Style=SKPaintStyle.Fill;
                ink.Color=color;
            }
            using var filter = blur > 0 ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal,blur*.5f) : null;
            ink.MaskFilter=filter;
            if (mask)
                canvas.DrawText("@#$%&?!+*"[(int)(phase*40+n*7)%9].ToString(),px,y,SKTextAlign.Left,ClusterFont(key.File,em),ink);
            else canvas.DrawText(blob,px,y,ink);
            ink.MaskFilter=null;
            if (span?.Strike == true || spoiler == "strike")
                canvas.DrawRect(px,cy,width,Math.Max(1,em/16),ink);
        }
        // Display annotations once the whole annotated range is visible.
        // Never leak hidden text through the reading or a partial reveal.
        if (decoration == null || span == null || part.Start != span.Start || spoiler != null ||
            span.Start < text.Start || span.Start+span.Length > text.Start+text.Length) return;
        void Note(string? value,float baseline)
        {
            if (string.IsNullOrEmpty(value)) return;
            using var small = new SKFont(Font(key.File).Typeface,em*.5f);
            ink.Color=original;
            canvas.DrawText(value,x+(float)run.Width/2,baseline,SKTextAlign.Center,small,ink);
        }
        Note(decoration.Ruby,y-em);
        Note(decoration.Phonetic,y+em*.66f);
    }

    private readonly Dictionary<Ink,SKTextBlob> animated = [];
    private void ClearAnimated()
    {
        foreach (var blob in animated.Values) blob.Dispose();
        animated.Clear();
    }
}
