// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace KNE;

/// <summary>Creates the scalable ornamental default background from editable theme colors.</summary>
public static class EnginePresentation
{
    internal static Thickness BackgroundFillMargin(Size viewport, Size stage)
    {
        double scale = Math.Min(viewport.Width / stage.Width, viewport.Height / stage.Height);
        if (!double.IsFinite(scale) || scale <= 0) return default;
        // Extend just the background into the margins. The 1280×720 layer
        // and its input coordinates continue to use uniform scaling.
        double horizontal = Math.Min(0, (stage.Width - viewport.Width / scale) / 2);
        double vertical = Math.Min(0, (stage.Height - viewport.Height / scale) / 2);
        return new(horizontal, vertical, horizontal, vertical);
    }

    internal static void ApplyDialogueTheme(GameTheme theme, Size stage, Border panel, TextBlock speaker, TextBlock dialogue)
    {
        var settings = theme.Dialogue;
        panel.Height = settings.Height == 240 ? 224 : settings.Height;
        panel.Margin = new(settings.Margin);
        double margins = settings.Margin * 2;
        panel.Width = Math.Min(960, stage.Width - margins);
        panel.MaxHeight = Math.Max(120, stage.Height - margins);
        panel.Padding = settings is { Height: 240, Padding: 24 } ? new(24, 16, 24, 16) : new(settings.Padding);
        panel.CornerRadius = new(settings.CornerRadius);
        panel.Background = ColorBrush(settings.BackgroundColor);
        panel.BorderBrush = ColorBrush(settings.BorderColor);
        speaker.FontSize = settings.SpeakerFontSize;
        speaker.Foreground = ColorBrush(settings.SpeakerColor);
        dialogue.FontSize = settings.FontSize;
        dialogue.Foreground = ColorBrush(settings.TextColor);
    }

    private static SolidColorBrush ColorBrush(string value)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        brush.Freeze();
        return brush;
    }

    /// <summary>Builds a frozen tiled brush, or a solid background when the pattern is disabled.</summary>
    public static Brush CreateBackground(GameTheme theme)
    {
        var background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(theme.BackgroundColor));
        if (!theme.Pattern || theme.PatternStyle != "ornament") { background.Freeze(); return background; }
        var ink = new SolidColorBrush((Color)ColorConverter.ConvertFromString(theme.PatternColor)) { Opacity = 0.35 };
        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            context.DrawRectangle(background, null, new Rect(0, 0, 240, 240));
            var pen = new Pen(ink, 1.3);
            for (int i = 0; i < 4; i++)
            {
                var geometry = Geometry.Parse($"M 120,20 C {20 + i * 10},50 {20 + i * 10},190 120,220 C {220 - i * 10},190 {220 - i * 10},50 120,20");
                context.DrawGeometry(null, pen, geometry);
            }
            context.DrawEllipse(ink, null, new Point(120, 120), 4, 4);
            context.DrawLine(pen, new Point(0, 120), new Point(240, 120));
            context.DrawLine(pen, new Point(120, 0), new Point(120, 240));
        }
        var brush = new DrawingBrush(drawing)
        {
            TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, 240, 240), Stretch = Stretch.Fill
        };
        brush.Freeze();
        return brush;
    }
}
