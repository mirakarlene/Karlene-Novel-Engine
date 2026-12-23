// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using KNE.Graphics.Abstractions;
using SkiaSharp;
using HB = HarfBuzzSharp;

namespace Kne.GraphicsPrototype.WindowProbe;

// Layout for the recorded C commands and the standalone typography probe.
// Shape the full logical run before selecting any visible clusters.
internal sealed class SceneTypography : ITextPainter, IDisposable
{
    private sealed record Run(SKTextBlob Blob, float X, float Y, uint Color);
    private sealed record FontFile(SKTypeface Typeface, HB.Face Face) : IDisposable
    {
        public void Dispose() { Face.Dispose(); Typeface.Dispose(); }
    }

    private readonly Dictionary<string, FontFile> fonts = new();
    private readonly Dictionary<(Rect Bounds, Text Label), List<Run>> cache = new();
    private readonly Dictionary<string, JsonElement> reference;
    private readonly List<object> trace = [];
    private readonly string folder;
    public int Layouts { get; private set; }

    internal SceneTypography(string manifest, string folder)
    {
        this.folder = folder;
        var scene = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(manifest));
        reference = scene.GetProperty("frames").EnumerateArray().Where(frame => frame.GetProperty("version").GetInt32() <= 2)
            .SelectMany(frame => frame.GetProperty("bounds").EnumerateArray())
            .Where(item => item.GetProperty("glyphs").GetArrayLength() > 0)
            .DistinctBy(item => item.GetProperty("text").GetString())
            .ToDictionary(item => item.GetProperty("text").GetString()!);
    }

    private FontFile Font(string name)
    {
        if (fonts.TryGetValue(name, out var font)) return font;
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), name);
        using var data = HB.Blob.FromFile(path);
        var face = SKTypeface.FromFile(path) ?? throw new InvalidDataException(name);
        return fonts[name] = new(face, new HB.Face(data, 0));
    }

    public void Draw(SKCanvas canvas, Rect bounds, Text text, SKPaint paint)
    {
        if (!cache.TryGetValue((bounds, text), out var runs))
        {
            // Diagnostic glyph data must not keep retired layouts alive
            // when the same window is reused by many sessions.
            if (cache.Count == 64)
            {
                Clear();
                trace.Clear();
            }
            cache.Add((bounds, text), runs = []);
            Layout(text, bounds, runs);
            Layouts++;
        }
        foreach (var run in runs)
        {
            paint.Color = new SKColor(run.Color);
            canvas.DrawText(run.Blob, (float)bounds.X + run.X, (float)bounds.Y + run.Y, paint);
        }
    }

    private void Layout(Text text, Rect bounds, List<Run> runs)
    {
        if (text.Family is not ("Segoe UI" or "Consolas") || text.Alignment == Alignment.Justify)
            throw new NotSupportedException($"Prototype typography: {text.Family} {text.Alignment}");
        bool recorded = reference.TryGetValue(text.Value, out var source) &&
            Math.Abs(source.GetProperty("x").GetDouble() - bounds.X) <= 1 &&
            Math.Abs(source.GetProperty("y").GetDouble() - bounds.Y) <= 1;
        int row = 0, lineStart = 0;
        float x = 0;
        float lineHeight = (float)(text.Size * 1.33);
        float baseline = (float)(text.Size * 1.079166666666667);
        if (text.Alignment == Alignment.Center) baseline += (float)(bounds.Height - lineHeight) / 2;

        void EndLine()
        {
            float shift = text.Alignment switch
            {
                Alignment.Center => ((float)bounds.Width - x) / 2,
                Alignment.Right => (float)bounds.Width - x,
                _ => 0
            };
            for (int i = lineStart; i < runs.Count; i++) runs[i] = runs[i] with { X = runs[i].X + shift };
            lineStart = runs.Count;
            x = 0;
            row++;
        }

        // The additional sample uses independent words on LTR lines, with
        // isolated RTL runs. This deliberately does not implement full UAX #9.
        foreach (Match token in Regex.Matches(text.Value, @"\n|[^\S\n]+|\S+"))
        {
            if (token.Value == "\n") { EndLine(); continue; }
            var style = text.Spans.FirstOrDefault(s => token.Index >= s.Start && token.Index < s.Start + s.Length);
            if (text.Spans.Any(s => (s.Start > token.Index && s.Start < token.Index + token.Length) ||
                (s.Start + s.Length > token.Index && s.Start + s.Length < token.Index + token.Length)))
                throw new NotSupportedException("Style changes within a word");
            var weight = style?.Weight ?? text.Weight;
            var size = (float)(style?.Size ?? text.Size);
            string file = text.Family == "Consolas" ? "consola.ttf" : (weight, style?.Italic == true) switch
            {
                (700, true) => "SEGOEUIZ.TTF", (700, false) => "SEGOEUIB.TTF",
                (600, false) => "SEGUISB.TTF", (400, true) => "SEGOEUII.TTF",
                (400, false) => "SEGOEUI.TTF", _ => throw new NotSupportedException("Font weight")
            };
            string value = token.Value;
            var selected = Font(file);
            if (!selected.Typeface.ContainsGlyphs(value))
            {
                file = "SEGUISYM.TTF";
                selected = Font(file);
                if (!selected.Typeface.ContainsGlyphs(value))
                {
                    if (StringInfo.ParseCombiningCharacters(value).Length != 1)
                        throw new NotSupportedException("Mixed fallback word");
                    value = "\uFFFD";
                    file = "SEGOEUI.TTF";
                    selected = Font(file);
                }
            }

            using var font = new HB.Font(selected.Face);
            font.SetFunctionsOpenType();
            font.SetScale((int)(size * 64), (int)(size * 64));
            using var buffer = new HB.Buffer();
            buffer.AddUtf16(value);
            buffer.GuessSegmentProperties();
            buffer.Language = new HB.Language(text.Language);
            font.Shape(buffer);
            var glyphs = buffer.GlyphInfos;
            var offsets = buffer.GlyphPositions;
            var advances = offsets.Select(o => o.XAdvance / 64f).ToArray();
            float y = baseline + row * lineHeight;
            if (recorded)
            {
                // In the WPF reference each line is a single run. Reuse its
                // measured advances and baseline, never its rasterized text.
                var expected = source.GetProperty("glyphs")[row];
                if (expected.GetProperty("font").GetString() != file || expected.GetProperty("size").GetSingle() != size ||
                    expected.GetProperty("weight").GetInt32() != weight)
                    throw new InvalidDataException("WPF run mismatch");
                y = expected.GetProperty("baseline")[1].GetSingle();
                advances = expected.GetProperty("advances").Deserialize<float[]>()!;
                if (advances.Length != glyphs.Length) throw new InvalidDataException("WPF cluster count");
            }
            else if (x > 0 && !string.IsNullOrWhiteSpace(value) && x + advances.Sum() > bounds.Width)
            {
                EndLine();
                y = baseline + row * lineHeight;
            }

            var ids = new List<ushort>();
            var positions = new List<SKPoint>();
            var clusters = glyphs.Select(g => (int)g.Cluster).Append(token.Length).Distinct().Order().ToArray();
            float cursor = 0;
            for (int i = 0; i < glyphs.Length; i++)
            {
                int cluster = (int)glyphs[i].Cluster;
                int end = clusters[Array.BinarySearch(clusters, cluster) + 1];
                if (token.Index + cluster >= text.Start && token.Index + end <= text.Start + text.Length)
                {
                    ids.Add(checked((ushort)glyphs[i].Codepoint));
                    positions.Add(new(cursor + offsets[i].XOffset / 64f, -offsets[i].YOffset / 64f));
                }
                cursor += advances[i];
            }
            if (ids.Count != 0)
            {
                using var skFont = new SKFont(selected.Typeface, size)
                {
                    Edging = SKFontEdging.Antialias, Subpixel = true, Hinting = SKFontHinting.None
                };
                using var builder = new SKTextBlobBuilder();
                builder.AddPositionedRun(ids.ToArray(), skFont, positions.ToArray());
                runs.Add(new(builder.Build() ?? throw new InvalidDataException("Text blob"), x, y, style?.Argb ?? text.Argb));
            }
            trace.Add(new { bounds, text.Alignment, input = token.Value, value, token.Index, file, size, weight, row, x, baseline = y,
                direction = buffer.Direction.ToString(), glyphs = ids, advances, text.Start, text.Length });
            x += cursor;
        }
        EndLine();
    }

    private void Clear()
    {
        foreach (var runs in cache.Values)
            foreach (var run in runs) run.Blob.Dispose();
        cache.Clear();
    }

    public void Dispose()
    {
        Clear();
        foreach (var font in fonts.Values) font.Dispose();
        File.WriteAllBytes(Path.Combine(folder, "glyphs.json"), JsonSerializer.SerializeToUtf8Bytes(trace));
    }
}
