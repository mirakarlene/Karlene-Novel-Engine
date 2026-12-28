// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using KNE.Graphics.Abstractions;
using SkiaSharp;
using HB = HarfBuzzSharp;

namespace KNE.Graphics.Typography;

public sealed record GlyphSample(string input, string value, int Index, string file, double size, int weight,
    int row, double x, double baseline, string direction, ushort[] glyphs, double[] advances, int Start, int Length);

// Window-owned. No dependence on a recording, UI toolkit or graphics API.
// Cache keys deliberately exclude absolute position, current colour and reveal.
public sealed partial class TextEngine(string fontDirectory) : ITextMetrics, IDisposable
{
    private sealed record Face(SKTypeface Typeface, HB.Face OpenType, double Ascent, double LineSpacing) : IDisposable
    {
        public void Dispose() { OpenType.Dispose(); Typeface.Dispose(); }
    }

    private readonly record struct Key(string Value, string File, double Size, string Language, string? Direction, double DisplayScale = 0);
    private sealed record Glyph(ushort Id, int Index, int End, double Advance, double Dx, double Dy);
    private sealed record Shape(Key Key, string Direction, Glyph[] Glyphs, double Top);
    private sealed record Part(Shape Shape, int Start, int Span, int Weight, double Spacing, bool Gap, bool Continues);
    private sealed record Placed(Part Part, int Row, double X, double Y, double Width, double LineTop = 0, double Centering = 0);
    private sealed record Layout(TextMetrics Metrics, List<Placed> Runs, List<Placed> InkRuns);
    private readonly record struct Ink(Shape Shape, double Spacing, int Start, int End);
    private readonly record struct Box(double Width, double Height, Text Label);

    // ImmutableArray compares storage identities. Two separately decoded snapshots
    // of the same line must still share a layout, including during typewriter ticks.
    private sealed class LayoutComparer : IEqualityComparer<Box>
    {
        public int GetHashCode(Box obj) => HashCode.Combine(obj.Width, obj.Height, obj.Label.Value, obj.Label.Size);
        public bool Equals(Box x, Box y)
        {
            var a = x.Label;
            var b = y.Label;
            if (x.Width != y.Width || x.Height != y.Height || a.Value != b.Value || a.Family != b.Family ||
                a.Language != b.Language || a.Size != b.Size || a.Weight != b.Weight || a.Alignment != b.Alignment ||
                a.DisplayScale != b.DisplayScale || a.CaptionAdvance != b.CaptionAdvance ||
                a.Indent != b.Indent || a.LineHeight != b.LineHeight || a.Left != b.Left || a.Right != b.Right ||
                a.Spans.Length != b.Spans.Length) return false;
            if (a.Spans == b.Spans) return true;
            for (int i = 0; i < a.Spans.Length; i++)
            {
                var s = a.Spans[i];
                var t = b.Spans[i];
                if (s.Start != t.Start || s.Length != t.Length || s.Weight != t.Weight || s.Italic != t.Italic ||
                    s.Size != t.Size || s.Spacing != t.Spacing || s.Language != t.Language ||
                    s.Direction != t.Direction || s.Family != t.Family) return false;
            }
            return true;
        }
    }

    private readonly Dictionary<string, Face> faces = new();
    private readonly Dictionary<Key, Shape> shapes = new();
    private readonly Dictionary<Box, Layout> layouts = new(new LayoutComparer());
    private readonly Dictionary<Ink, SKTextBlob> blobs = new();
    private bool disposed;
    public int Shapes { get; private set; }
    public int Layouts { get; private set; }
    public int MaskBuilds { get; private set; }
    public int CachedMaskBytes => maskBytes;
    public int Blobs { get; private set; }
    public Action<GlyphSample>? Trace { get; init; }

    private Face Font(string file)
    {
        if (faces.TryGetValue(file, out var face)) return face;
        string path = Path.Combine(fontDirectory, file);
        using var data = HB.Blob.FromFile(path);
        var typeface = SKTypeface.FromFile(path) ?? throw new InvalidDataException(file);
        try
        {
            // Use the installed font's horizontal header, not a measured
            // reference frame. Ascender, descender and gap are signed FUnits.
            var header = typeface.GetTableData(0x68686561); // hhea
            double Metric(int offset) => (double)BinaryPrimitives.ReadInt16BigEndian(header.AsSpan(offset)) / typeface.UnitsPerEm;
            double ascent = Metric(4);
            double spacing = ascent - Metric(6) + Metric(8);
            return faces[file] = new(typeface, new HB.Face(data, 0), ascent, spacing);
        }
        catch { typeface.Dispose(); throw; }
    }

    private Shape Form(Key key)
    {
        if (shapes.TryGetValue(key, out var result)) return result;
        using var font = new HB.Font(Font(key.File).OpenType);
        font.SetFunctionsOpenType();
        // WPF glyph advances are expressed in thousandths of the em.
        // Keep offsets at the same scale until placement in logical units.
        font.SetScale(1000, 1000);
        using var buffer = new HB.Buffer();
        buffer.AddUtf16(key.Value);
        buffer.GuessSegmentProperties();
        buffer.Language = new HB.Language(key.Language);
        if (key.Direction != null) buffer.Direction = key.Direction == "rtl" ? HB.Direction.RightToLeft : HB.Direction.LeftToRight;
        font.Shape(buffer);
        var info = buffer.GlyphInfos;
        var positions = buffer.GlyphPositions;
        var clusters = info.Select(g => (int)g.Cluster).Append(key.Value.Length).Distinct().Order().ToArray();
        var glyphs = new Glyph[info.Length];
        double unit = key.Size / 1000;
        double top = 0;
        for (int i = 0; i < info.Length; i++)
        {
            int index = (int)info[i].Cluster;
            var pos = positions[i];
            if (font.TryGetGlyphExtents(info[i].Codepoint, out var extents))
                top = Math.Min(top, -(extents.YBearing + pos.YOffset) * unit);
            double advance = pos.XAdvance * unit;
            if (key.DisplayScale > 0) advance = Math.Round(advance * key.DisplayScale) / key.DisplayScale;
            glyphs[i] = new(checked((ushort)info[i].Codepoint), index, clusters[Array.BinarySearch(clusters, index) + 1],
                advance, pos.XOffset * unit, -pos.YOffset * unit);
        }
        if (shapes.Count >= 512) shapes.Clear();
        Shapes++;
        return shapes[key] = new(key, buffer.Direction.ToString(), glyphs, top);
    }

    private Dictionary<string,string> aliases = new(StringComparer.Ordinal);

    // Per-display aliases, never OS-wide font installation. A change in the
    // file behind a family invalidates cached shaping as well as glyph masks.
    public void SetProjectFonts(Dictionary<string,string> files)
    {
        if (aliases.Count == files.Count && files.All(p => aliases.GetValueOrDefault(p.Key) == p.Value)) return;
        ClearCache();
        foreach (var old in aliases.Values.Except(files.Values))
            if (faces.Remove(old, out var face)) face.Dispose();
        aliases = new(files, StringComparer.Ordinal);
    }

    private string FileName(string family, int weight, bool italic) => aliases.TryGetValue(family, out var file) ? file : family switch
    {
        "Consolas" => (weight >= 600, italic) switch
        {
            (true, true) => "consolaz.ttf",
            (true, false) => "consolab.ttf",
            (false, true) => "consolai.ttf",
            _ => "consola.ttf"
        },
        "Segoe UI" => (weight, italic) switch
        {
            (700, true) => "SEGOEUIZ.TTF",
            (700, false) => "SEGOEUIB.TTF",
            (600, true) => "SEGUISBI.TTF",
            (600, false) => "SEGUISB.TTF",
            (300, false) => "SEGOEUIL.TTF",
            (400, true) => "SEGOEUII.TTF",
            (400, false) => "SEGOEUI.TTF",
            _ => throw new NotSupportedException("Font weight")
        },
        _ => throw new NotSupportedException(family)
    };

    private IEnumerable<Part> Parts(Text label, Match word)
    {
        // Split at style and fallback boundaries, never between a base and
        // a combining mark. Preserve source offsets if replacement uses one glyph.
        var starts = StringInfo.ParseCombiningCharacters(word.Value);
        for (int n = 0; n < starts.Length;)
        {
            int first = n;
            int start = word.Index + starts[n];
            int i = 0;
            while (i < label.Spans.Length && label.Spans[i].Start + label.Spans[i].Length <= start) i++;
            int span = i < label.Spans.Length && label.Spans[i].Start <= start ? i : -1;
            var style = span >= 0 ? label.Spans[span] : null;
            int end = style != null ? style.Start + style.Length : i < label.Spans.Length ? label.Spans[i].Start : label.Value.Length;
            int weight = style?.Weight ?? label.Weight;
            string file = FileName(style?.Family ?? label.Family, weight, style?.Italic == true);
            string Segment(int k) => word.Value[starts[k]..(k + 1 < starts.Length ? starts[k + 1] : word.Length)];
            string value = Segment(n++);
            bool replacement = false;
            if (!Font(file).Typeface.ContainsGlyphs(value))
            {
                file = "SEGUISYM.TTF";
                if (!Font(file).Typeface.ContainsGlyphs(value))
                {
                    replacement = true;
                    file = "SEGOEUI.TTF";
                    value = "\uFFFD";
                }
            }
            else
            {
                while (n < starts.Length && word.Index + starts[n] < end && Font(file).Typeface.ContainsGlyphs(Segment(n))) n++;
                value = word.Value[starts[first]..(n < starts.Length ? starts[n] : word.Length)];
            }
            var shape = Form(new(value, file, style?.Size ?? label.Size, style?.Language ?? label.Language, style?.Direction, label.DisplayScale));
            if (replacement && Segment(first).Length > 1)
                shape = shape with { Glyphs = [.. shape.Glyphs.Select(g => g with { End = Segment(first).Length })] };
            yield return new(shape, start, span, weight, style?.Spacing ?? 0, string.IsNullOrWhiteSpace(value),
                start + (replacement ? Segment(first).Length : value.Length) < end);
        }
    }

    private static double Step(Part part, int i)
    {
        var g = part.Shape.Glyphs;
        return g[i].Advance + ((i + 1 < g.Length ? g[i + 1].Index != g[i].Index : part.Continues) ? part.Spacing : 0);
    }

    private Layout Resolve(Rect bounds, Text label)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var box = new Box(bounds.Width, label.Alignment == Alignment.Center ? bounds.Height : 0, label);
        if (layouts.TryGetValue(box, out var cached)) return cached;
        var lines = ImmutableArray.CreateBuilder<LineMetrics>();
        var runs = new List<Placed>();
        var hits = ImmutableArray.CreateBuilder<TextHit>();
        double width = Math.Max(0, bounds.Width - label.Left - label.Right);
        var primary = Font(FileName(label.Family, label.Weight, false));
        double x = label.Indent, y = 0, size = label.Size;
        int lineStart = 0, first = 0;
        void EndLine(int end, bool wrap)
        {
            double lineSpacing = primary.LineSpacing;
            double height = Math.Round(size * lineSpacing * label.LineHeight / 100 * 300) / 300;
            // Round the paragraph font ascent and line
            // spacing individually to the reference's 1/300 DIP grid.
            double baseline = y + Math.Round(size * primary.Ascent * 300) / 300
                + size * lineSpacing * (label.LineHeight / 100 - 1) / 2;
            if (label.DisplayScale > 0)
            {
                height = Math.Round(height * label.DisplayScale) / label.DisplayScale;
                baseline = y + Math.Round((baseline - y) * label.DisplayScale) / label.DisplayScale;
            }
            double shift = label.Left + (label.Alignment switch
            {
                Alignment.Center => (width - (label.CaptionAdvance ?? x)) / 2,
                Alignment.Right => width - x,
                _ => 0
            });
            int gaps = 0;
            if (wrap && label.Alignment == Alignment.Justify)
                for (int i = first; i < runs.Count - 1; i++) if (runs[i].Part.Gap) gaps++;
            double extra = gaps > 0 ? Math.Max(0, width - x) / gaps : 0;
            for (int i = first; i < runs.Count; i++)
            {
                var r = runs[i];
                runs[i] = r with { X = r.X + shift, Y = baseline, LineTop = y };
                if (r.Part.Gap && i < runs.Count - 1) shift += extra;
            }
            lines.Add(new(lineStart, end - lineStart, baseline, x + extra * gaps, height));
            lineStart = end;
            first = runs.Count;
            x = 0;
            y += height;
            size = label.Size;
        }

        foreach (Match token in Regex.Matches(label.Value, @"\r\n|[\r\n]|[^\S\r\n\u00a0]+|[\S\u00a0]+"))
        {
            if (token.Value is "\n" or "\r" or "\r\n")
            {
                EndLine(token.Index, false);
                lineStart = token.Index + token.Length;
                x = label.Indent;
                continue;
            }
            int start = runs.Count;
            double advance = 0;
            foreach (var part in Parts(label, token))
            {
                double w = 0;
                for (int i = 0; i < part.Shape.Glyphs.Length; i++) w += Step(part, i);
                runs.Add(new(part, 0, advance, 0, w));
                advance += w;
            }
            // Wrap the complete word even when it contains multiple styles.
            if (start > first && !runs[start].Part.Gap && x + advance > width)
            {
                var word = runs.GetRange(start, runs.Count - start);
                runs.RemoveRange(start, word.Count);
                EndLine(token.Index, true);
                runs.AddRange(word);
            }
            for (int i = start; i < runs.Count; i++)
            {
                var run = runs[i];
                runs[i] = run with { X = x + run.X, Row = lines.Count };
                size = Math.Max(size, run.Part.Shape.Key.Size);
            }
            x += advance;
        }
        EndLine(label.Value.Length, false);
        double vertical = label.Alignment == Alignment.Center ? (bounds.Height - y) / 2 : 0;
        var tops = new double[lines.Count];
        for (int i = 0; i < lines.Count; i++)
        {
            tops[i] = i == 0 ? vertical : tops[i - 1] + lines[i - 1].Height;
            lines[i] = lines[i] with { Baseline = lines[i].Baseline + vertical };
        }
        for (int i = 0; i < runs.Count; i++)
        {
            var run = runs[i] = runs[i] with { Y = runs[i].Y + vertical, Centering = vertical };
            var part = run.Part;
            var glyphs = part.Shape.Glyphs;
            double left = run.X;
            double top = tops[run.Row];
            for (int g = 0; g < glyphs.Length;)
            {
                var cluster = glyphs[g];
                double right = left;
                do { right += Step(part, g++); } while (g < glyphs.Length && glyphs[g].Index == cluster.Index);
                hits.Add(new(part.Start + cluster.Index, cluster.End - cluster.Index, run.Row,
                    new(left, top, Math.Max(0, right - left), lines[run.Row].Height)));
                left = right;
            }
        }
        if (layouts.Count >= 64) layouts.Clear();
        Layouts++;
        var metrics = new TextMetrics(lines.ToImmutable(), hits.ToImmutable())
        {
            InkTop = runs.Count == 0 ? 0 : runs.Min(r => r.Y + r.Part.Shape.Top)
        };
        return layouts[box] = new(metrics, runs, JoinInk(label, runs));
    }

    // DirectWrite samples a continuous run from a single fractional origin.
    // Keep word boundaries for wrapping, trace and hits. Only join glyphs
    // that retain their original UTF-16 indices and measured advances.
    private static List<Placed> JoinInk(Text label, List<Placed> runs)
    {
        if (label.Alignment == Alignment.Justify || runs.Count < 2) return runs;
        bool Simple(Part p) => p.Spacing == 0 && p.Shape.Direction == "LeftToRight" &&
            !p.Shape.Key.Value.Contains('\uFFFD') &&
            p.Shape.Glyphs.All(g => g.End == g.Index + 1 && g.Dx == 0 && g.Dy == 0);
        List<Placed>? joined = null;
        for (int i = 0; i < runs.Count;)
        {
            var a = runs[i];
            var key = a.Part.Shape.Key;
            int j = i + 1, end = a.Part.Start + key.Value.Length;
            if (Simple(a.Part))
            {
                while (j < runs.Count && runs[j].Row == a.Row)
                {
                    var p = runs[j].Part;
                    if (p.Span != a.Part.Span || p.Start != end ||
                        end - a.Part.Start + p.Shape.Key.Value.Length > 1024 ||
                        p.Shape.Key with { Value = key.Value } != key || !Simple(p)) break;
                    end += p.Shape.Key.Value.Length;
                    j++;
                }
            }
            if (j > i + 1)
            {
                joined ??= runs.GetRange(0, i);
                var glyphs = new List<Glyph>();
                for (int k = i; k < j; k++)
                {
                    int shift = runs[k].Part.Start - a.Part.Start;
                    foreach (var g in runs[k].Part.Shape.Glyphs)
                        glyphs.Add(shift == 0 ? g : g with { Index = g.Index + shift, End = g.End + shift });
                }
                var shape = a.Part.Shape with
                {
                    Key = key with { Value = label.Value[a.Part.Start..end] }, Glyphs = glyphs.ToArray()
                };
                a = a with { Part = a.Part with { Shape = shape }, Width = runs[j-1].X + runs[j-1].Width - a.X };
            }
            joined?.Add(a);
            i = j;
        }
        return joined ?? runs;
    }

    public TextMetrics Measure(Rect bounds, Text text) => Resolve(bounds, text).Metrics;

    private readonly record struct RasterKey(Ink Ink, float Scale, int Phase, int Vertical, SKColor Color, SKPointI Snapped);
    private sealed record Raster(SKImage Image, SKPointI Offset);
    private readonly Dictionary<RasterKey, Raster?> masks = new();
    private int maskBytes;
    private bool useDirectWrite = OperatingSystem.IsWindows();

    private bool DrawMask(SKCanvas canvas, Ink ink, float x, float y, double originY, Text label, Placed run, SKColor color, double? sourceScale)
    {
        if (!useDirectWrite || color.Alpha != 255 || ink.Shape.Direction != "LeftToRight") return false;
        var m = canvas.TotalMatrix;
        if (m.SkewX != 0 || m.SkewY != 0 || m.ScaleX <= 0 || Math.Abs(m.ScaleX - m.ScaleY) > .002 ||
            m.Persp0 != 0 || m.Persp1 != 0 || m.Persp2 != 1) return false;
        float scale = (float)(sourceScale ?? m.ScaleX);
        if (!float.IsFinite(scale) || scale <= 0) return false;
        var point = sourceScale == null ? m.MapPoint(x, y) : new SKPoint(x * scale, y * scale);
        float left = MathF.Floor(point.X);
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y)) return false;
        int phase = (int)Math.Round((point.X - left) * (3 * 65536));
        // Snap the line origin and ascent in the same precision as the
        // transform. Their sum need not equal the transformed baseline.
        // Keep this residual in inverse texture coordinates (16.16).
        // In an enlarged target the line origin includes the layout
        // translation. Use the original DIP value rather than subtracting
        // the ascent again from the already rounded float coordinate.
        double origin = scale > 1 ? originY : 0;
        double line = run.LineTop + (scale > 1 ? run.Centering : 0);
        float top = (float)(origin + line) * scale;
        float ascent = (float)(run.Y - line) * scale;
        float baseline = (float)(origin + run.Y) * scale;
        int vertical = scale < WindowsGlyphs.ReducedScale ? 0 : (int)MathF.Floor(((top + ascent) - baseline) * 65536);
        if (vertical is < -65535 or > 65535) return false;
        // Display-mode glyphs are hinted at the monitor DPI before
        // scaling to the stage. Sample in local layer coordinates to avoid
        // accumulating fixed-point error from the top of the window. Include
        // two rows above the first ink for mask padding and bilinear filtering.
        bool display = ink.Shape.Key.DisplayScale > 0;
        var snapped = default(SKPointI);
        if (display)
        {
            left = MathF.Round(point.X);
            var viewport = m.MapPoint((float)label.ViewportLeft, (float)label.ViewportTop);
            snapped = new((int)(left - MathF.Floor(viewport.X)),
                (int)(MathF.Round(point.Y) - MathF.Floor(viewport.Y)) + 2);
            phase = vertical = 0;
        }
        var key = new RasterKey(ink, scale, phase, vertical, color, snapped);
        if (!masks.TryGetValue(key, out var mask))
        {
            try { mask = CreateMask(key); }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                useDirectWrite = false;
                return false;
            }
            int bytes = mask == null ? 0 : mask.Image.Width * mask.Image.Height * 4;
            if (masks.Count >= 512 || maskBytes + bytes > 8 * 1024 * 1024) ClearMasks();
            if (mask != null) MaskBuilds++;
            maskBytes += bytes;
            masks.Add(key, mask);
        }
        if (mask == null) return false;
        // The clip and compositing group are still active in device space.
        // Native-scale text needs no second sampling pass.
        canvas.Save();
        try
        {
            canvas.ResetMatrix();
            float dx = left + mask.Offset.X, dy = MathF.Round(point.Y) + mask.Offset.Y;
            if (sourceScale == null)
                canvas.DrawImage(mask.Image, dx, dy);
            else
            {
                // Only the glyph texture needs the source grid. Sampling
                // the cached ink here avoids another full-size render target.
                float sx = m.ScaleX / scale, sy = m.ScaleY / scale;
                var dest = SKRect.Create(m.TransX + dx * sx, m.TransY + dy * sy,
                    mask.Image.Width * sx, mask.Image.Height * sy);
                canvas.DrawImage(mask.Image, dest, new SKSamplingOptions(SKFilterMode.Linear));
            }
        }
        finally { canvas.Restore(); }
        return true;
    }

    private Raster? CreateMask(RasterKey key)
    {
        var ink = key.Ink;
        var shape = ink.Shape;
        if (shape.Glyphs.Length > 1024 || ink.Start != 0) return null;
        var visible = shape.Glyphs.TakeWhile(g => g.End <= ink.End).ToArray();
        // Multi-code-unit clusters (including a precomposed glyph formed
        // from base + accent) must use the same positioned run through
        // preview, recovery and replay. Never split the cluster for a mask.
        if (visible.Length == 0 || visible.Any(g => g.Dx != 0 || g.Dy != 0 ||
            g.Id == 0 || g.End - g.Index != 1)) return null;
        // Preserve cluster-level spacing. An offset or a non-monotone
        // sequence must keep the original positioned Skia run.
        for (int i = 1; i < visible.Length; i++)
            if (visible[i].Index < visible[i-1].Index ||
                (visible[i].Index == visible[i-1].Index && ink.Spacing != 0)) return null;
        var image = WindowsGlyphs.Rasterize(Path.Combine(fontDirectory, shape.Key.File),
            (float)shape.Key.Size, key.Scale, [.. visible.Select(g => g.Id)],
            [.. visible.Select(g => (float)(g.Advance + ink.Spacing))],
            key.Phase, key.Vertical, key.Color, (float)shape.Key.DisplayScale, key.Snapped, out var offset);
        return image == null ? null : new(image, offset);
    }

    private void ClearMasks()
    {
        foreach (var mask in masks.Values) mask?.Image.Dispose();
        masks.Clear();
        maskBytes = 0;
    }

    public void Draw(SKCanvas canvas, Rect bounds, Text label, SKPaint paint, double? sourceScale = null) =>
        Draw(canvas, bounds, label, paint, sourceScale, label.Seconds);

    public void Draw(SKCanvas canvas, Rect bounds, Text label, SKPaint paint, double? sourceScale, double seconds)
    {
        foreach (var run in Resolve(bounds, label).InkRuns)
        {
            var part = run.Part;
            var shape = part.Shape;
            var key = shape.Key;
            var glyphs = shape.Glyphs;
            int start = Math.Max(0, label.Start - part.Start);
            int end = label.Start + label.Length - part.Start;
            if (glyphs.Length == 0 || end <= start) continue;
            end = Math.Min(end, Math.Max(key.Value.Length, glyphs[^1].End));
            var ink = new Ink(shape, part.Spacing, start, end);
            var style = part.Span < 0 ? null : label.Spans[part.Span];
            paint.Color = new SKColor(style?.Argb ?? label.Argb);
            float x = (float)(bounds.X + run.X), y = (float)(bounds.Y + run.Y);
            if (style?.Decoration != null || label.Motion != null)
            {
                PaintClusters(canvas,bounds,label,run,style,start,end,x,y,paint,seconds);
                continue;
            }
            if (!DrawMask(canvas, ink, x, y, bounds.Y, label, run, paint.Color, sourceScale))
            {
                if (!blobs.TryGetValue(ink, out var blob))
                {
                    var ids = new List<ushort>();
                    var positions = new List<SKPoint>();
                    double cursor = 0;
                    for (int i = 0; i < glyphs.Length; i++)
                    {
                        var g = glyphs[i];
                        if (g.Index >= start && g.End <= end)
                        {
                            ids.Add(g.Id);
                            positions.Add(new((float)(cursor + g.Dx), (float)-g.Dy));
                        }
                        cursor += Step(part, i);
                    }
                    if (ids.Count == 0) continue;
                    using var font = new SKFont(Font(key.File).Typeface, (float)key.Size)
                    {
                        Edging = SKFontEdging.Antialias,
                        Subpixel = true,
                        // Fit stems at rasterization time. HarfBuzz advances and
                        // cluster bounds still control layout and pointer hits.
                        Hinting = SKFontHinting.Normal
                    };
                    using var builder = new SKTextBlobBuilder();
                    builder.AddPositionedRun(ids.ToArray(), font, positions.ToArray());
                    if (blobs.Count >= 512) ClearBlobs();
                    blobs.Add(ink, blob = builder.Build() ?? throw new InvalidDataException("Text blob"));
                    Blobs++;
                }
                canvas.DrawText(blob, x, y, paint);
            }
            if (style?.Strike == true)
            {
                float offset = (float)key.Size * .3f;
                foreach (var hit in Resolve(bounds, label).Metrics.Clusters)
                    if (hit.Start >= part.Start + start && hit.Start + hit.Length <= part.Start + end)
                        canvas.DrawRect((float)(bounds.X + hit.Bounds.X), y - offset, (float)hit.Bounds.Width,
                            Math.Max(1, (float)key.Size / 16), paint);
            }
        }
    }

    // Diagnostics are opt-in. Avoid retaining traces or recomputing shaping in
    // normal rendering. Even a partially revealed cluster uses the full advance.
    public void Describe(Rect bounds, Text label)
    {
        if (Trace == null) return;
        foreach (var run in Resolve(bounds, label).Runs)
        {
            var p = run.Part;
            var s = p.Shape;
            var k = s.Key;
            var visible = s.Glyphs.Where(g => p.Start + g.Index >= label.Start && p.Start + g.End <= label.Start + label.Length);
            Trace(new(label.Value.Substring(p.Start, Math.Min(label.Value.Length - p.Start, k.Value.Length)), k.Value,
                p.Start, k.File, k.Size, p.Weight, run.Row, run.X, run.Y, s.Direction,
                [.. visible.Select(g => g.Id)], [.. s.Glyphs.Select(g => g.Advance)], label.Start, label.Length));
        }
    }

    private void ClearBlobs()
    {
        foreach (var blob in blobs.Values) blob.Dispose();
        blobs.Clear();
    }

    // Keep font faces shared by the current layout and the next paint.
    public void ClearCache()
    {
        ClearMasks();
        ClearBlobs();
        shapes.Clear();
        ClearAnimated();
        layouts.Clear();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        clusterInk?.Dispose();
        clusterFont?.Dispose();
        ClearCache();
        foreach (var face in faces.Values) face.Dispose();
        faces.Clear();
    }
}
