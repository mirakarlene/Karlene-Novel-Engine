// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

namespace Lidara.UI.Core;

public abstract partial class UiComponent
{
    internal long Id;
    internal bool Focused;
    internal UiVisual Visual;
    internal bool MeasureDirty = true;
    internal UiSize Constraint, Desired, Extent;
    internal UiLine Line;
    internal UiTextLayout? TextLayout;
    internal double LineWidth;
    internal bool LineDirty = true;
    internal bool HasPlacement;
    internal UiNode Placed;

    /// <summary>Describe the component after binding. Use immutable values, without device or model references.</summary>
    protected virtual UiVisual Describe() => default;

    internal void RefreshVisual()
    {
        var next = Describe();
        next.Validate();
        // Clear secrets before caching semantic or drawing data. Editor offsets
        // for passwords are expressed in displayed graphemes, one per bullet.
        if (next.Editor is { } editor)
        {
            if (next.Semantics.Password && !editor.Password)
                throw new InvalidOperationException("Password fields require a protected editor.");
            var style = next.Text ?? throw new InvalidOperationException("An editor requires a text style.");
            next = next with
            {
                Text = editor.Viewport == null ? editor.Display(style, Focused) : null,
                Semantics = next.Semantics with
                {
                    Role = "edit", Password = editor.Password, ReadOnly = editor.Viewport?.ReadOnly == true,
                    Value = editor.Password ? null : editor.Value
                }
            };
        }
        else if (next.Semantics.Password)
            next = next with
            {
                Semantics = next.Semantics with { Value = null },
                Text = next.Text is { } secret ? secret with { Value = UiTextLayout.Mask(secret.Value) } : null
            };
        // Keep paint, accessibility and post-layout transforms out of the
        // measurement key. A tint change must not remeasure a text run.
        LineDirty |= next.Text?.Value != Visual.Text?.Value || next.Text?.Size != Visual.Text?.Size ||
            next.Text?.Wrap != Visual.Text?.Wrap || next.Text?.Monospace != Visual.Text?.Monospace;
        MeasureDirty |= LineDirty || next.Layout != Visual.Layout;
        Visual = next;
    }
}

public sealed partial class UiRoot
{
    private void Measure(UiComponent node, UiSize available)
    {
        if (!node.MeasureDirty && node.Constraint == available) return;
        measured++;
        var visual = node.Visual;
        var layout = visual.Layout;
        double inset = 2 * layout.Padding;
        double width = Math.Max(0, (layout.Width ?? available.Width) - inset);
        double height = Math.Max(0, (layout.Height ?? available.Height) - inset);
        bool row = layout.Flow is UiFlow.Row or UiFlow.ScrollRow;
        bool column = layout.Flow is UiFlow.Column or UiFlow.ScrollColumn;

        // A stack offers unlimited space only along its stacking axis. The
        // parent clips overflow and uses the full extent to clamp scrolling.
        var constraint = new UiSize(row ? double.PositiveInfinity : width,
            column ? double.PositiveInfinity : height);
        double w = 0, h = 0;
        foreach (var child in node.Children)
        {
            Measure(child, constraint);
            w = row ? w + child.Desired.Width : Math.Max(w, child.Desired.Width);
            h = column ? h + child.Desired.Height : Math.Max(h, child.Desired.Height);
        }
        double gaps = Math.Max(0, node.Children.Length - 1) * layout.Gap;
        if (row) w += gaps;
        if (column) h += gaps;
        node.Extent = new(w, h);

        double lineWidth = visual.Text?.Wrap == true ? width : double.PositiveInfinity;
        if (node.LineDirty || node.LineWidth != lineWidth)
        {
            node.Line = default;
            node.TextLayout = null;
            node.LineWidth = lineWidth;
            if (visual.Text is { } text)
            {
                if (textMetrics == null) throw new InvalidOperationException("Text requires IUiTextMetrics.");
                var metrics = text.Monospace ? textMetrics.Monospace : textMetrics;
                node.TextLayout = metrics.Shape(text.Value, text.Size, lineWidth);
                var line = node.TextLayout?.Metrics ?? metrics.Measure(text.Value, text.Size);
                if (!double.IsFinite(line.Width + line.Height + line.Baseline) ||
                    line.Width < 0 || line.Height < 0 || line.Baseline < 0 || line.Baseline > line.Height)
                    throw new InvalidOperationException("Invalid host text metrics.");
                node.Line = line;
                lines++;
            }
            node.LineDirty = false;
        }
        node.Desired = new(layout.Width ?? Math.Min(available.Width, Math.Max(w, node.Line.Width) + inset),
            layout.Height ?? Math.Min(available.Height, Math.Max(h, node.Line.Height) + inset));
        node.Constraint = available;
        node.MeasureDirty = false;
    }

    private void Arrange(UiComponent node, int parent, UiTransform origin, UiSize size, UiRect clip,
        bool disabled, List<UiNode> nodes, List<UiDraw> draws)
    {
        var visual = node.Visual;
        var layout = visual.Layout;
        var move = visual.Placement;
        UiTransform transform = new(origin.X + origin.Scale * move.X, origin.Y + origin.Scale * move.Y,
            origin.Scale * (move.Scale ?? 1));
        UiRect local = new(0, 0, size.Width, size.Height);
        int index = nodes.Count;
        var semantics = visual.Semantics with { Disabled = disabled || visual.Semantics.Disabled };
        var snapshot = node.Placed;
        if (!node.HasPlacement || snapshot.Local != local || snapshot.Transform != transform || snapshot.Clip != clip)
        {
            arranged++;
            snapshot = new(node.Id, node.Key, parent, index, local, transform, transform.Map(local),
                clip, semantics, visual.HitTest);
            // Cache geometry only. Do not retain obsolete accessible values after a rebind.
            node.Placed = snapshot with { Semantics = default };
            node.HasPlacement = true;
        }
        // Reordering and semantic changes can leave every coordinate unchanged.
        snapshot = snapshot with { Parent = parent, Order = index, Semantics = semantics, HitTest = visual.HitTest };
        nodes.Add(snapshot);
        var visible = snapshot.Visible;
        if (!visible.IsEmpty) Emit(node, index, local, draws);
        if (node.Children.Length == 0) return;

        double pad = layout.Padding;
        double width = Math.Max(0, size.Width - pad * 2);
        double height = Math.Max(0, size.Height - pad * 2);
        var inner = visible.Intersect(transform.Map(new(pad, pad, width, height)));
        bool row = layout.Flow is UiFlow.Row or UiFlow.ScrollRow;
        bool column = layout.Flow is UiFlow.Column or UiFlow.ScrollColumn;
        double x = pad, y = pad;
        if (layout.Flow == UiFlow.ScrollRow)
            x -= Math.Clamp(move.Scroll, 0, Math.Max(0, node.Extent.Width - width));
        if (layout.Flow == UiFlow.ScrollColumn)
            y -= Math.Clamp(move.Scroll, 0, Math.Max(0, node.Extent.Height - height));
        foreach (var child in node.Children)
        {
            var spec = child.Visual.Layout;
            var slot = new UiSize(row ? child.Desired.Width : spec.Width ?? width,
                column ? child.Desired.Height : spec.Height ?? height);
            var position = new UiTransform(transform.X + x * transform.Scale,
                transform.Y + y * transform.Scale, transform.Scale);
            Arrange(child, index, position, slot, inner, semantics.Disabled, nodes, draws);
            if (row) x += slot.Width + layout.Gap;
            if (column) y += slot.Height + layout.Gap;
        }
    }

    private static void Emit(UiComponent node, int index, UiRect local, List<UiDraw> draws)
    {
        var visual = node.Visual;
        if (visual.Fill is { } fill) draws.Add(new(index, UiPrimitive.Fill, local, fill));
        if (visual.ProgressColor is { } color && visual.Semantics.Progress is { } fraction && fraction > 0)
            draws.Add(new(index, UiPrimitive.Fill, local with { Width = local.Width * fraction }, color));
        if (visual.Image is { } key) draws.Add(new(index, UiPrimitive.Image, local, Data: key));
        if (visual.Text is { } text)
        {
            double padding = visual.Layout.Padding;
            var rect = new UiRect(padding, padding, local.Width - 2 * padding, local.Height - 2 * padding);
            if (!rect.IsEmpty)
            {
                // Unwrapped fields scroll just enough to expose the caret.
                // Keep the clip fixed and reuse the offset for hit testing and IME.
                double offset = !text.Wrap && text.Caret is { } cursor && node.TextLayout is { } single
                    ? Math.Max(0, single.Caret(cursor).X - rect.Width + 1) : 0;
                void Decorate(UiRect cell, uint color)
                {
                    var r = rect.Intersect(cell with { X = rect.X + cell.X - offset, Y = rect.Y + cell.Y });
                    if (!r.IsEmpty) draws.Add(new(index, UiPrimitive.Fill, r, color));
                }

                if (node.TextLayout is { } plan && text.Caret is { } focus && text.Anchor is { } anchor)
                    foreach (var selected in plan.Selection(focus, anchor)) Decorate(selected, 0x805689de);
                draws.Add(new(index, UiPrimitive.Text, rect, text.Color, text.Value, text.Size,
                    node.Line.Baseline, node.TextLayout, offset) { Monospace = text.Monospace });
                if (node.TextLayout is { } layout && text.Caret is { } caret)
                {
                    if (text.CompositionStart is { } start)
                        foreach (var cell in layout.Selection(start, caret))
                            Decorate(cell with { Y = cell.Y + cell.Height - 1, Height = 1 }, text.Color);
                    var bar = layout.Caret(caret);
                    Decorate(bar with { X = Math.Min(bar.X, rect.Width - 1 + offset) }, text.Color);
                }
            }
        }
        if (node.Focused && visual.FocusColor is { } focusColor)
            draws.Add(new(index, UiPrimitive.Outline, local, focusColor, Size: 2));
        else if (visual.Outline is { } stroke)
            draws.Add(new(index, UiPrimitive.Outline, local, stroke, Size: visual.StrokeWidth));
    }
}
