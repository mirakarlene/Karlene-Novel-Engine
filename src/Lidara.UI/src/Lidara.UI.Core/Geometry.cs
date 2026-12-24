// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

namespace Lidara.UI.Core;

/// <summary>Width and height in local units, or available space during measurement.</summary>
public readonly record struct UiSize(double Width, double Height);

/// <summary>Half-open rectangle. Empty intersections never receive input.</summary>
public readonly record struct UiRect(double X, double Y, double Width, double Height)
{
    /// <summary>True when no area remains.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>Exclude the right and bottom edges to give shared boundaries a single owner.</summary>
    public bool Contains(double x, double y) => x >= X && y >= Y && x < X + Width && y < Y + Height;

    /// <summary>Clip in the same coordinate system as the caller.</summary>
    public UiRect Intersect(UiRect other)
    {
        double x = Math.Max(X, other.X), y = Math.Max(Y, other.Y);
        double right = Math.Min(X + Width, other.X + other.Width);
        double bottom = Math.Min(Y + Height, other.Y + other.Height);
        return right <= x || bottom <= y ? default : new(x, y, right - x, bottom - y);
    }
}

/// <summary>Translation and uniform scale from local coordinates into physical pixels.</summary>
public readonly record struct UiTransform(double X, double Y, double Scale)
{
    /// <summary>Map the origin and extent together without intermediate pixel rounding.</summary>
    public UiRect Map(UiRect rect) =>
        new(X + Scale * rect.X, Y + Scale * rect.Y, rect.Width * Scale, rect.Height * Scale);

    /// <summary>Map a coordinate in the target back to the component.</summary>
    public (double X, double Y) ToLocal(double x, double y) => ((x - X) / Scale, (y - Y) / Scale);
}

/// <summary>Client pixels and device DPI. An optional fixed canvas is fitted and centered in the client.</summary>
public readonly record struct UiViewport(int PixelWidth, int PixelHeight, double Dpi = 96, UiSize? Canvas = null)
{
    /// <summary>Empty surfaces suspend frame delivery.</summary>
    public bool IsEmpty => PixelWidth == 0 || PixelHeight == 0;

    /// <summary>Logical area available to the root, in DIPs or fixed canvas units.</summary>
    public UiSize LogicalSize => IsEmpty ? default : Canvas ?? new(PixelWidth * 96d / Dpi, PixelHeight * 96d / Dpi);

    /// <summary>Project the logical canvas once, including any letterbox offsets.</summary>
    public UiTransform Projection
    {
        get
        {
            if (IsEmpty) return default;
            if (Canvas is not { } size) return new(0, 0, Dpi / 96);
            var scale = Math.Min(PixelWidth / size.Width, PixelHeight / size.Height);
            return new((PixelWidth - size.Width * scale) / 2, (PixelHeight - size.Height * scale) / 2, scale);
        }
    }

    internal void Validate()
    {
        if (PixelWidth < 0 || PixelHeight < 0 || (!IsEmpty && (!double.IsFinite(Dpi) || Dpi <= 0)) ||
            Canvas is { } c && (!double.IsFinite(c.Width) || !double.IsFinite(c.Height) || c.Width <= 0 || c.Height <= 0))
            throw new ArgumentOutOfRangeException(nameof(UiViewport));
    }
}
