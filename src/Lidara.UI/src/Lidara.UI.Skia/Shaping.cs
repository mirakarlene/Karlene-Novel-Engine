// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Text;
using Lidara.UI.Core;
using SkiaSharp;
using HB = HarfBuzzSharp;

namespace Lidara.UI.Skia;

public sealed partial class SkiaReceiver
{
    /// <summary>Optional host Unicode bidi resolver. Without it support is limited to simple runs.</summary>
    public Func<string, int, int, bool, IReadOnlyList<UiBidiRun>>? ResolveBidi { get; init; }

    private readonly HB.Face face;
    private readonly HB.Font shaper;

    private sealed class GlyphPlan(List<UiTextRow> rows, List<UiCluster> clusters,
        List<ushort> glyphs, List<SKPoint> positions) : UiTextLayout(rows, clusters)
    {
        internal readonly ushort[] Glyphs = glyphs.ToArray();
        internal readonly SKPoint[] Positions = positions.ToArray();
    }

    /// <summary>Shape in logical space once. A plan stores managed positions, never the canvas or font.</summary>
    public UiTextLayout Shape(string text, double size, double maxWidth)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(text);
        font.Size = (float)size;
        var metrics = font.Metrics;
        double height = metrics.Descent - metrics.Ascent;
        int scale = Math.Max(1, checked((int)Math.Round(size * 64)));
        shaper.SetScale(scale, scale);

        var rows = new List<UiTextRow>();
        var cells = new List<UiCluster>();
        var glyphs = new List<ushort>();
        var positions = new List<SKPoint>();
        var starts = StringInfo.ParseCombiningCharacters(text).Append(text.Length).ToArray();
        int count = starts.Length - 1;
        var advances = new double[count];

        // Keep paragraph direction across wraps. Estimate breaks from shaped
        // advances, then reshape at each break for context-dependent glyphs.
        int first = 0;
        for (int end = 0; end <= count; end++)
        {
            if (end < count && text[starts[end]] is not ('\n' or '\r')) continue;
            bool rtl = false;
            for (int i = first; i < end; i++)
            {
                var rune = Rune.GetRuneAt(text, starts[i]);
                if (!Rune.IsLetter(rune)) continue;
                rtl = IsRtl(rune);
                break;
            }
            if (double.IsFinite(maxWidth) && first < end)
            {
                Line(first, end, rtl, true);
                while (first < end)
                {
                    int wrap = first, lastSpace = first;
                    double used = 0;
                    while (wrap < end && (wrap == first || used + advances[wrap] <= maxWidth))
                    {
                        if (text[starts[wrap]] is ' ' or '\t') lastSpace = wrap + 1;
                        used += advances[wrap++];
                    }
                    if (wrap < end && lastSpace > first) wrap = lastSpace;
                    Line(first, wrap, rtl, false);
                    first = wrap;
                }
            }
            else Line(first, end, rtl, false);
            first = end + 1;
        }

        return new GlyphPlan(rows, cells, glyphs, positions);

        void Line(int from, int to, bool rtl, bool measure)
        {
            double x = 0, top = rows.Count * height, baseline = top - metrics.Ascent;
            var runs = new List<(int Start, int End, bool Rtl)>();
            if (ResolveBidi != null && from < to)
            {
                foreach (var range in ResolveBidi(text, starts[from], starts[to] - starts[from], rtl))
                {
                    int a = Array.BinarySearch(starts, range.Start);
                    int b = Array.BinarySearch(starts, range.Start + range.Length);
                    if (a < from || b <= a || b > to)
                        throw new InvalidOperationException("The bidi resolver split a grapheme or returned an invalid range.");
                    runs.Add((a, b, range.RightToLeft));
                }
            }
            else
            {
                bool current = rtl;
                int start = from;
                for (int i = from; i < to; i++)
                {
                    var rune = Rune.GetRuneAt(text, starts[i]);
                    // Numeric runs retain their own order inside an RTL paragraph.
                    bool next = Rune.IsDigit(rune) ? false : Rune.IsLetter(rune) ? IsRtl(rune) : current;
                    if (next == current) continue;
                    if (start < i) runs.Add((start, i, current));
                    start = i;
                    current = next;
                }
                if (start < to) runs.Add((start, to, current));
                if (rtl) runs.Reverse();
            }

            foreach (var run in runs)
            {
                using var buffer = new HB.Buffer();
                int offset = starts[run.Start];
                buffer.AddUtf16(text.AsSpan(offset, starts[run.End] - offset));
                buffer.GuessSegmentProperties();
                buffer.Direction = run.Rtl ? HB.Direction.RightToLeft : HB.Direction.LeftToRight;
                shaper.Shape(buffer);
                var info = buffer.GetGlyphInfoSpan();
                var pos = buffer.GetGlyphPositionSpan();
                // Several glyphs can share a cluster, or one ligature can span
                // several graphemes. Divide its advance only at legal caret stops.
                var groups = new Dictionary<int, double>();
                for (int i = 0; i < info.Length; i++)
                {
                    int index = Array.BinarySearch(starts, offset + (int)info[i].Cluster);
                    if (index < 0) index = ~index - 1;
                    groups[index] = groups.GetValueOrDefault(index) + pos[i].XAdvance / 64d;
                    if (measure) continue;
                    glyphs.Add((ushort)info[i].Codepoint);
                    positions.Add(new((float)(x + pos[i].XOffset / 64d), (float)(baseline - pos[i].YOffset / 64d)));
                    x += pos[i].XAdvance / 64d;
                }
                int limit = run.End;
                for (int i = run.End - 1; i >= run.Start; i--)
                {
                    if (!groups.TryGetValue(i, out var advance)) continue;
                    for (int j = i; j < limit; j++) advances[j] = advance / (limit - i);
                    limit = i;
                }
                if (measure) continue;
                double left = cells.Count > 0 && cells[^1].Line == rows.Count
                    ? cells[^1].Bounds.X + cells[^1].Bounds.Width : 0;
                for (int j = 0; j < run.End - run.Start; j++)
                {
                    int i = run.Rtl ? run.End - j - 1 : run.Start + j;
                    cells.Add(new(starts[i], starts[i + 1] - starts[i], rows.Count,
                        new(left, top, advances[i], height), run.Rtl));
                    left += advances[i];
                }
            }
            if (!measure) rows.Add(new(starts[from], starts[to], top, height, baseline, x));
        }
    }

    private static bool IsRtl(Rune rune) => rune.Value is >= 0x590 and <= 0x8ff
        or >= 0xfb1d and <= 0xfdff or >= 0xfe70 and <= 0xfeff;
}
