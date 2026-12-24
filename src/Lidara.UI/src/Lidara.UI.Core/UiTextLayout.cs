// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using System.Globalization;

namespace Lidara.UI.Core;

/// <summary>Directional range of the original UTF-16 string in visual run order.</summary>
public readonly record struct UiBidiRun(int Start, int Length, bool RightToLeft);

/// <summary>One visual grapheme cell. Offsets and lengths refer to the displayed UTF-16 string.</summary>
public readonly record struct UiCluster(int Start, int Length, int Line, UiRect Bounds, bool RightToLeft)
{
    internal int Left => RightToLeft ? Start + Length : Start;
    internal int Right => RightToLeft ? Start : Start + Length;
}

/// <summary>Logical range excluding the line terminator. Baseline is relative to the layout origin.</summary>
public readonly record struct UiTextRow(int Start, int End, double Top, double Height, double Baseline, double Width);

/// <summary>Immutable visual cells and logical ranges. No graphics handles cross the frame boundary.</summary>
public class UiTextLayout
{
    /// <summary>Cells ordered by row and increasing visual x, including spaces.</summary>
    public IReadOnlyList<UiCluster> Clusters { get; }
    /// <summary>All lines including empty trailing lines.</summary>
    public IReadOnlyList<UiTextRow> Rows { get; }
    /// <summary>Layout bounds and first baseline.</summary>
    public UiLine Metrics { get; }

    /// <summary>Freeze a shaped paragraph. All indices must fall on grapheme boundaries.</summary>
    public UiTextLayout(IEnumerable<UiTextRow> rows, IEnumerable<UiCluster> clusters)
    {
        Rows = Array.AsReadOnly(rows.ToArray());
        Clusters = Array.AsReadOnly(clusters.ToArray());
        if (Rows.Count == 0) throw new ArgumentException("Expected at least one row.", nameof(rows));
        Metrics = new(Rows.Max(r => r.Width), Rows[^1].Top + Rows[^1].Height, Rows[0].Baseline);
    }

    /// <summary>Nearest insertion point, including whitespace and the end of empty lines.</summary>
    public int Hit(double x, double y)
    {
        int line = 0;
        while (line + 1 < Rows.Count && Rows[line + 1].Top <= y) line++;
        int end = Rows[line].Start;
        foreach (var cell in Clusters)
        {
            if (cell.Line != line) continue;
            if (x < cell.Bounds.X + cell.Bounds.Width / 2) return cell.Left;
            end = cell.Right;
        }
        return end;
    }

    /// <summary>Leading caret, preferring the next line at a soft wrap.</summary>
    public UiRect Caret(int offset)
    {
        int line = Rows.Count - 1;
        while (line > 0 && Rows[line].Start > offset) line--;
        var row = Rows[line];
        double x = 0;
        foreach (var cell in Clusters)
        {
            if (cell.Line != line) continue;
            if (offset >= cell.Start && offset < cell.Start + cell.Length)
            {
                x = cell.Bounds.X + (cell.RightToLeft ? cell.Bounds.Width : 0);
                break;
            }
            if (offset == cell.Start + cell.Length)
                x = cell.Bounds.X + (cell.RightToLeft ? 0 : cell.Bounds.Width);
        }
        return new(x, row.Top, 1, row.Height);
    }

    /// <summary>Visual rectangles in the selected logical interval, which can be disjoint for RTL.</summary>
    public IEnumerable<UiRect> Selection(int a, int b)
    {
        if (a == b) yield break;
        foreach (var cell in Clusters)
            if (cell.Start < Math.Max(a, b) && cell.Start + cell.Length > Math.Min(a, b))
                yield return cell.Bounds;
    }

    internal int Adjacent(int offset, bool left)
    {
        var caret = Caret(offset);
        // Keep both ends of a ligature reachable. At a wrap, cross to the
        // nearest stop on the adjoining line instead of splitting a grapheme.
        int? candidate = null;
        double distance = double.PositiveInfinity;
        foreach (var cell in Clusters)
        {
            if (cell.Bounds.Y != caret.Y) continue;
            double edge = cell.Bounds.X + (left ? 0 : cell.Bounds.Width);
            double delta = left ? caret.X - edge : edge - caret.X;
            if (delta <= 0 || delta >= distance) continue;
            distance = delta;
            candidate = left ? cell.Left : cell.Right;
        }
        if (candidate.HasValue) return candidate.Value;
        var y = caret.Y + (left ? -.5 : 1.5) * caret.Height;
        if (y < 0 || y >= Metrics.Height) return offset;
        int other = Hit(left ? double.PositiveInfinity : 0, y);
        if (other != offset) return other;
        // A soft break has the same UTF-16 offset on both lines. Move one
        // grapheme further so the arrow cannot stick at that shared offset.
        if (left)
        {
            for (int i = Clusters.Count - 1; i >= 0; i--)
                if (Clusters[i].Bounds.Y < caret.Y) return Clusters[i].Left;
        }
        else
        {
            foreach (var cell in Clusters)
                if (cell.Bounds.Y > caret.Y) return cell.Right;
        }
        return offset;
    }

    internal static string Mask(string value) =>
        new('•', StringInfo.ParseCombiningCharacters(value).Length);
}
