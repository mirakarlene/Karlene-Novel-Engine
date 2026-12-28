// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;

namespace KNE;

// Scene pickers reflect the runtime contract. The project browser below also
// recognises files that can be stored in a project but cannot be played directly.
internal static class SceneResourceFilters
{
    internal static string ImagePattern { get; } = Pattern(ResourcePaths.ImageExtensions);
    private static readonly string AudioPattern = Pattern(ResourcePaths.AudioExtensions);
    internal static string Music { get; } = $"Музыка ({AudioPattern})|{AudioPattern}";

    internal static string Pattern(IEnumerable<string> extensions) =>
        string.Join(';', extensions.Select(extension => "*" + extension));
}

internal static class ProjectFileFormats
{
    internal static ProjectFileFormat Krl => ProjectFormatCatalog.Krl;
    internal static ProjectFileFormat Graph => ProjectFormatCatalog.Graph;
    internal static ProjectFileFormat Lua => ProjectFormatCatalog.Lua;
    internal static ProjectFileFormat VisualLua => ProjectFormatCatalog.VisualLua;
    internal static ProjectFileFormat Csv => ProjectFormatCatalog.Csv;
    internal static IReadOnlyList<ProjectFileFormat[]> CreateGroups => ProjectFormatCatalog.CreateGroups;
    internal static IReadOnlyList<ProjectFileFormat[]> ImportGroups => ProjectFormatCatalog.ImportGroups;

    internal const string Page = "M5,1 H19 L27,9 V31 H5 Z M19,1 V9 H27";
    internal const string FolderShape = "M2,7 H13 L16,11 H30 V27 H2 Z";
    internal const string LuaMark = "M11,20 A5,5 0 1 0 21,20 A5,5 0 1 0 11,20 M21,14 A2,2 0 1 0 25,14 A2,2 0 1 0 21,14";
    // Each realized tree row has its own visual, but the icon outlines are immutable.
    private static readonly Geometry PageGeometry = FrozenGeometry(Page);
    private static readonly Geometry FolderGeometry = FrozenGeometry(FolderShape);
    private static readonly Geometry TableGeometry = FrozenGeometry("M9,14 H23 V25 H9 Z M9,18 H23 M9,21.5 H23 M16,14 V25");
    private static readonly Geometry LuaGeometry = FrozenGeometry(LuaMark);
    private static Geometry FrozenGeometry(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }

    internal static FrameworkElement BlankFileIcon()
    {
        var icon = new Path { Data = PageGeometry, Width = 32, Height = 32, StrokeThickness = 1.5 };
        icon.SetResourceReference(Shape.StrokeProperty, "Editor.Text");
        return icon;
    }

    internal static FrameworkElement Icon(ProjectFileFormat format)
    {
        var color = new SolidColorBrush((Color)ColorConverter.ConvertFromString(format.Color));
        var canvas = new System.Windows.Controls.Canvas { Width = 32, Height = 32 };
        canvas.Children.Add(new Path { Data = format.IsDirectory ? FolderGeometry : PageGeometry, Stroke = color, StrokeThickness = 1.5 });
        if (format == Csv)
        {
            canvas.Children.Add(new Path
            {
                Data = TableGeometry,
                Stroke = color, StrokeThickness = 1
            });
        }
        else if (format.Extension is ".lua" or ".vlua")
        {
            var mark = new Path { Data = LuaGeometry, Fill = color };
            if (format == VisualLua) mark.RenderTransform = new RotateTransform(180, 16, 19);
            canvas.Children.Add(mark);
        }
        else if (!format.IsDirectory)
        {
            var symbol = new System.Windows.Controls.TextBlock { Text = format.Symbol, Foreground = color, FontWeight = FontWeights.Bold, Width = 32, TextAlignment = TextAlignment.Center };
            System.Windows.Controls.Canvas.SetTop(symbol, 12);
            canvas.Children.Add(symbol);
        }
        return canvas;
    }

    internal static string HtmlIcon(ProjectFileFormat format)
    {
        string mark = format.Extension is ".lua" or ".vlua"
            ? $"""<path fill="currentColor" d="{LuaMark}"{(format == VisualLua ? " transform=\"rotate(180 16 19)\"" : "")}/>"""
            : $"""<text x="16" y="25" text-anchor="middle" fill="currentColor" font-size="13" font-weight="bold">{System.Net.WebUtility.HtmlEncode(format.Symbol)}</text>""";
        return $"""<svg aria-hidden="true" width="32" height="32" viewBox="0 0 32 32" style="vertical-align:middle;color:{format.Color}"><path fill="none" stroke="currentColor" stroke-width="1.5" d="{Page}"/>{mark}</svg>""";
    }
}
