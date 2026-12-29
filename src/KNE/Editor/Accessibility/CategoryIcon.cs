// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;

namespace KNE;

/// <summary>Category symbols remain meaningful when hue cannot be distinguished.</summary>
public sealed class CategoryIcon : FrameworkElement
{
    /// <summary>Identifies the category represented by this symbol.</summary>
    public static readonly DependencyProperty GroupProperty = DependencyProperty.Register(nameof(Group), typeof(string), typeof(CategoryIcon), new FrameworkPropertyMetadata("narrative", FrameworkPropertyMetadataOptions.AffectsRender, Changed));
    /// <summary>Gets or sets the catalog group ID.</summary>
    public string Group { get => (string)GetValue(GroupProperty); set => SetValue(GroupProperty, value); }
    /// <summary>Defines the symbol ink.</summary>
    public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(nameof(Foreground), typeof(Brush), typeof(CategoryIcon), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>Gets or sets the symbol ink.</summary>
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    /// <summary>Creates a non-interactive category badge, hidden in the normal mode.</summary>
    public CategoryIcon() { Width = Height = 18; IsHitTestVisible = false; Update(); }
    private static void Changed(DependencyObject view, DependencyPropertyChangedEventArgs args) => ((CategoryIcon)view).Update();
    private void Update()
    {
        string label = BlockLibrary.Groups.FirstOrDefault(group => group.Id == Group)?.Title ?? LuaPalette.Groups.FirstOrDefault(group => group.Id == Group)?.Title ?? Group;
        ToolTip = label; AutomationProperties.SetName(this, "Категория: " + label);
        BlockAccessibility.Decorate(this, Group, mode => Visibility = mode.Badges || BlockLibrary.Groups.Any(g => g.Id == Group && g.Icon.Length > 0) ? Visibility.Visible : Visibility.Collapsed);
    }
    /// <summary>Returns a stable silhouette discriminator for a category.</summary>
    /// <param name="group">Catalog group ID.</param><returns>A vector symbol name.</returns>
    public static string SymbolFor(string group) => CategorySymbols.SymbolFor(group);
    private static readonly Dictionary<string, Geometry> symbols = Build();
    private static Dictionary<string, Geometry> Build()
    {
        var paths = CategorySymbols.Paths;
        return paths.ToDictionary(pair => pair.Key, pair => { var geometry = Geometry.Parse(pair.Value); geometry.Freeze(); return geometry; });
    }
    internal static Geometry GeometryFor(string group) => symbols[SymbolFor(group)];
    protected override void OnRender(DrawingContext dc)
    {
        if (BlockLibrary.Groups.FirstOrDefault(g => g.Id == Group)?.Icon is { Length: > 0 } icon)
        {
            dc.DrawText(new FormattedText(icon, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI Symbol"), Math.Min(ActualWidth, ActualHeight), Foreground, VisualTreeHelper.GetDpi(this).PixelsPerDip), new Point()); return;
        }
        dc.PushTransform(new ScaleTransform(ActualWidth / 24, ActualHeight / 24)); dc.DrawGeometry(Foreground, null, GeometryFor(Group)); dc.Pop();
    }
}
