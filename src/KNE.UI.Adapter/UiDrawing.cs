// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using KNE.Graphics.Abstractions;
using Lidara.UI.Core;

namespace KNE.UI.Adapter;

// A host style supplies properties that do not belong in the portable
// toolkit, such as project font runs or the radius of a game panel.
public readonly record struct UiInk(Text? Label = null, Rectangle? Shape = null, double? GroupOpacity = null);

public sealed class UiDrawing(ITextMetrics fonts, string family, string language) : IFrameReceiver, IUiTextMetrics
{
    public UiFrame? Current { get; private set; }

    // Opt in for editable views only. A text layout carries hit cells for
    // caret placement, selection and preedit, unnecessary for static labels.
    public bool EditorLayout { get; set; }

    public UiTextLayout? Shape(string text, double size, double maxWidth)
    {
        if (!EditorLayout || double.IsFinite(maxWidth)) return null;
        var measured = fonts.Measure(new(0, 0, 1_000_000, size), Label(text, size, 0));
        if (measured.Lines.Length != 1) return null;
        var line = measured.Lines[0];
        var cells = measured.Clusters;
        var clusters = new UiCluster[cells.Length];
        for (int i = 0; i < cells.Length; i++)
        {
            var c = cells[i];
            bool rtl = (i > 0 && cells[i - 1].Start > c.Start) ||
                (i + 1 < cells.Length && cells[i + 1].Start < c.Start);
            clusters[i] = new(c.Start, c.Length, 0, new(c.Bounds.X, c.Bounds.Y, c.Bounds.Width, c.Bounds.Height), rtl);
        }
        return new([new(0, text.Length, 0, line.Height, line.Baseline, line.Advance)], clusters);
    }

    public void Receive(UiFrame frame) => Current = frame;

    private Text Label(string value, double size, uint color) => new(value, family, language, size, 400, color, []);

    public UiLine Measure(string text, double size)
    {
        var lines = fonts.Measure(new(0, 0, 1_000_000, size), Label(text, size, 0)).Lines;
        return new(lines.Max(l => l.Advance), lines.Sum(l => l.Height), lines[0].Baseline);
    }

    // The logical canvas is fixed. The game projection (including DPI and
    // letterboxing) is applied once, by the renderer and its inverse for hits.
    public ImmutableArray<Draw> Translate(string layer, Func<UiNode, UiInk>? style = null,
        Func<string, Asset>? image = null, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (Current is not { Viewport: { } viewport } frame || viewport.Projection != new UiTransform(0, 0, 1))
            throw new InvalidOperationException("Expected a logical UI canvas at unit scale.");
        var result = ImmutableArray.CreateBuilder<Draw>(frame.Commands.Count);
        foreach (var command in frame.Commands)
        {
            token.ThrowIfCancellationRequested();
            var node = frame.Nodes[command.Node];
            var ink = style?.Invoke(node) ?? default;
            var bounds = RectOf(node.Transform.Map(command.Rect));
            var clip = RectOf(node.Clip);
            double scale = node.Transform.Scale;
            Paint paint;
            switch (command.Kind)
            {
                case UiPrimitive.Fill:
                    paint = ink.Shape is { } shape ? shape with { Argb = command.Color } : new Rectangle(command.Color);
                    break;
                case UiPrimitive.Outline:
                    paint = new Rectangle(0, 0, command.Color, command.Size * scale);
                    break;
                case UiPrimitive.Image:
                    paint = new Image(image?.Invoke(command.Data!) ??
                        throw new NotSupportedException("Unbound UI image: " + command.Data));
                    break;
                case UiPrimitive.Text:
                    if (command.TextOffset != 0 || command.Rect != node.Local)
                        clip = RectOf(node.Visible.Intersect(node.Transform.Map(command.Rect)));
                    var text = ink.Label ?? Label(command.Data!, command.Size * scale, command.Color);
                    if (text.Value != command.Data || text.Size != command.Size * scale || text.Argb != command.Color)
                        throw new InvalidDataException("Mismatched UI label: " + node.Key);
                    if (command.TextOffset != 0)
                    {
                        double move = command.TextOffset * scale;
                        bounds = bounds with { X = bounds.X - move, Width = bounds.Width + move };
                    }
                    // Warm exactly the layout key consumed by the borrowed GPU text painter.
                    fonts.Measure(bounds, text);
                    paint = text;
                    break;
                default: throw new NotSupportedException(command.Kind.ToString());
            }
            result.Add(new Draw(bounds, clip, paint, Layer: layer) { GroupOpacity = ink.GroupOpacity ?? 1 });
        }
        token.ThrowIfCancellationRequested();
        return result.MoveToImmutable();
    }

    public static Rect RectOf(UiRect r) => new(r.X, r.Y, r.Width, r.Height);
}
