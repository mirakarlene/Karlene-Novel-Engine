// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

namespace Lidara.UI.Core;

/// <summary>Stacking and overflow policy. Scroll offsets are clamped to the measured extent.</summary>
public enum UiFlow
{
    /// <summary>Children share the same origin. Later children are on top.</summary>
    Overlay,
    /// <summary>Horizontal stack.</summary>
    Row,
    /// <summary>Vertical stack.</summary>
    Column,
    /// <summary>Horizontal viewport over a row.</summary>
    ScrollRow,
    /// <summary>Vertical viewport over a column.</summary>
    ScrollColumn
}

/// <summary>Size in logical units. An unspecified dimension stretches in an overlay or across a stack.</summary>
public readonly record struct UiLayout(UiFlow Flow = UiFlow.Overlay, double? Width = null,
    double? Height = null, double Gap = 0, double Padding = 0);

/// <summary>Post-layout translation, uniform zoom about the local origin and scroll distance.</summary>
public readonly record struct UiPlacement(double X = 0, double Y = 0, double? Scale = null, double Scroll = 0);

/// <summary>Scroll position and extent in the same logical units (rows or DIP).</summary>
public readonly record struct UiScroll(int First, int Page, int Count)
{
    /// <summary>Largest first unit that leaves a full viewport.</summary>
    public int Maximum => Math.Max(0, Count - Page);
}

/// <summary>Accessible identity, value and state. Actions are provided by the host.</summary>
public readonly record struct UiSemantics(string? Role = null, string? Name = null, string? Value = null,
    bool Disabled = false, bool? Selected = null, string? Action = null, bool Password = false, bool Modal = false,
    UiScroll? Scroll = null, double? Progress = null, bool SkipTab = false)
{
    /// <summary>Expose immutable values while retaining keyboard focus and selection.</summary>
    public bool ReadOnly { get; init; }
}

/// <summary>Text measured by the host. Color is straight ARGB.</summary>
public readonly record struct UiText(string Value, double Size, uint Color, bool Wrap = false,
    int? Caret = null, int? Anchor = null, int? CompositionStart = null)
{
    /// <summary>Use the receiver's optional fixed-pitch font.</summary>
    public bool Monospace { get; init; }
}

/// <summary>Advance, line height and baseline relative to the line top.</summary>
public readonly record struct UiLine(double Width, double Height, double Baseline);

/// <summary>Host service used only when a text run needs measuring.</summary>
public interface IUiTextMetrics
{
    /// <summary>Fixed-pitch metrics, falling back to the default face.</summary>
    IUiTextMetrics Monospace => this;

    /// <summary>Measure a single line in logical units with the output font.</summary>
    UiLine Measure(string text, double size);

    /// <summary>Return a shared layout for drawing and editing, or null for a metrics-only receiver.</summary>
    UiTextLayout? Shape(string text, double size, double maxWidth) => null;
}

/// <summary>Device-independent component description. Fill and outline use straight ARGB.</summary>
public readonly record struct UiVisual(UiLayout Layout = default, UiPlacement Placement = default,
    UiSemantics Semantics = default, bool HitTest = false, uint? Fill = null, uint? Outline = null,
    double StrokeWidth = 1, string? Image = null, UiText? Text = null, UiEditor? Editor = null,
    uint? FocusColor = null, uint? ProgressColor = null)
{
    internal void Validate()
    {
        static bool Invalid(double value) => !double.IsFinite(value) || value < 0;
        if (Semantics.Progress is { } fraction && (!double.IsFinite(fraction) || fraction < 0 || fraction > 1) ||
            Semantics.Scroll is { } scroll && (scroll.Count < 0 || scroll.Page <= 0 ||
                scroll.First < 0 || scroll.First > scroll.Maximum) ||
            !Enum.IsDefined(Layout.Flow) || Invalid(Layout.Width ?? 0) || Invalid(Layout.Height ?? 0) ||
            Invalid(Layout.Padding) || Invalid(Layout.Gap) || !double.IsFinite(Placement.X) ||
            !double.IsFinite(Placement.Y) || !double.IsFinite(Placement.Scroll) ||
            Placement.Scale is { } scale && (Invalid(scale) || scale == 0) ||
            Outline != null && (Invalid(StrokeWidth) || StrokeWidth == 0) ||
            Text is { } text && (text.Value == null || Invalid(text.Size) || text.Size == 0))
            throw new ArgumentOutOfRangeException(nameof(UiVisual));
    }
}

/// <summary>A snapshot in paint order. Parent is the parent index or -1. Clip and bounds use physical pixels.</summary>
public readonly record struct UiNode(long Id, string Key, int Parent, int Order, UiRect Local,
    UiTransform Transform, UiRect Bounds, UiRect Clip, UiSemantics Semantics, bool HitTest)
{
    /// <summary>Shared by hit testing, drawing and accessibility. An empty rectangle is offscreen.</summary>
    public UiRect Visible => Bounds.Intersect(Clip);
}

/// <summary>Primitive interpreted in the referenced node's local coordinates.</summary>
public enum UiPrimitive
{
    /// <summary>Solid rectangle.</summary>
    Fill,
    /// <summary>Inside outline.</summary>
    Outline,
    /// <summary>Borrowed host image stretched to the rectangle.</summary>
    Image,
    /// <summary>Single line at the specified baseline.</summary>
    Text
}

/// <summary>Immutable command. Data is an image key or text. Size is stroke width or font size.</summary>
public readonly record struct UiDraw(int Node, UiPrimitive Kind, UiRect Rect, uint Color = 0,
    string? Data = null, double Size = 0, double Baseline = 0, UiTextLayout? Layout = null,
    double TextOffset = 0)
{
    /// <summary>Use the same fixed-pitch face as the layout.</summary>
    public bool Monospace { get; init; }
}

/// <summary>Cumulative work performed by a root, including failed deliveries.</summary>
public readonly record struct UiLayoutStatistics(long Measured, long Arranged, long Lines, long Commands);
