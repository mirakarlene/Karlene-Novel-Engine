// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace KNE;

/// <summary>Uses the same geometry and styles for live games and frozen scene previews.</summary>
internal sealed class GameplayUiPresenter
{
    private readonly Grid scene;
    private readonly Border dialogue;
    private readonly TextBlock speaker;
    private readonly TextBlock text;
    private readonly StackPanel choices;
    private readonly Grid choiceLayer;
    private readonly IReadOnlyDictionary<string, Button> buttons;
    private readonly string root;
    private readonly Dictionary<DependencyObject, Dictionary<DependencyProperty, object>> originals = [];
    private readonly List<(FrameworkElement Child, DependencyObject Parent, int Index)> moved = [];
    private readonly SceneAssetCache assets;
    private readonly bool ownsCache;
    private GameplayUiConfiguration[]? rendered;
    private Button[] renderedChoices = [];
    private ChoicePlacement? renderedChoicePlacement;
    private ChoiceTextAlignment? renderedChoiceAlignment;
    private Grid? centeredChoiceArea;

    public GameplayUiPresenter(Grid scene, Border dialogue, TextBlock speaker, TextBlock text, StackPanel choices,
        Grid choiceLayer, IReadOnlyDictionary<string, Button> buttons, string root, SceneAssetCache? assets = null)
    {
        this.scene = scene; this.dialogue = dialogue; this.speaker = speaker; this.text = text;
        this.choices = choices; this.choiceLayer = choiceLayer; this.buttons = buttons; this.root = root;
        ownsCache = assets == null; this.assets = assets ?? new();
    }

    public void Apply(SceneVisuals visuals, StoryFrame story)
    {
        var currentChoices = choices.Children.OfType<Button>().ToArray();
        var placement = story.Kind == "choice" ? story.ChoicePlacement : null;
        var alignment = story.Kind == "choice" ? story.ChoiceTextAlignment : null;
        if (placement == renderedChoicePlacement && alignment == renderedChoiceAlignment && currentChoices.SequenceEqual(renderedChoices) &&
            (ReferenceEquals(rendered, visuals.UiConfigurations) || rendered is not null && rendered.SequenceEqual(visuals.UiConfigurations))) return;
        var focused = Keyboard.FocusedElement as UIElement;
        Restore();
        if (placement == ChoicePlacement.AboveCenter)
            MoveChoicesAboveCenter(visuals.UiConfigurations.LastOrDefault(entry => entry.Target == "choice")?.Style.Width ?? 600);
        foreach (var entry in visuals.UiConfigurations)
        {
            if (entry.Target == "dialogue") ApplyDialogue(entry.Style);
            else if (entry.Target == "choice")
            {
                // Older choices can still be positioned by Configure Button. An explicit placement
                // takes precedence over that geometry while retaining its button styling.
                if (placement == null)
                {
                    MoveToScene(choices, dialogue);
                    ApplyGeometry(choices, entry.Style, false);
                    Set(choices, FrameworkElement.WidthProperty, entry.Style.Width);
                }
                foreach (var button in currentChoices)
                {
                    ApplyButton(button, entry.Style, position: false);
                    if (placement != null) Set(button, FrameworkElement.WidthProperty, double.NaN);
                }
            }
            else if (buttons.TryGetValue(entry.Target, out var button))
            {
                MoveToScene(button, entry.Target is "rollback" or "history" ? dialogue : button.Parent as FrameworkElement);
                ApplyButton(button, entry.Style, position: true);
            }
        }
        // The block's setting takes precedence over Configure Button for text only. Stretch
        // the label so wrapped lines can align against the button's full content width.
        if (alignment is { } choiceAlignment)
            foreach (var button in currentChoices)
            {
                Set(button, Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch);
                if (button.Content is TextBlock label)
                    Set(label, TextBlock.TextAlignmentProperty, choiceAlignment switch
                    {
                        ChoiceTextAlignment.Right => TextAlignment.Right,
                        ChoiceTextAlignment.Center => TextAlignment.Center,
                        ChoiceTextAlignment.Justify => TextAlignment.Justify,
                        _ => TextAlignment.Left
                    });
            }
        rendered = visuals.UiConfigurations;
        renderedChoices = currentChoices;
        renderedChoicePlacement = placement;
        renderedChoiceAlignment = alignment;
        if (focused is { IsVisible: true, IsEnabled: true, IsKeyboardFocused: false }) focused.Focus();
    }

    public void Reset()
    {
        var focused = Keyboard.FocusedElement as UIElement;
        Restore(); rendered = null; renderedChoices = []; renderedChoicePlacement = null; renderedChoiceAlignment = null;
        if (ownsCache) assets.Clear();
        if (focused is { IsVisible: true, IsEnabled: true, IsKeyboardFocused: false }) focused.Focus();
    }

    private void ApplyDialogue(GameplayUiStyle style)
    {
        ApplyGeometry(dialogue, style, true);
        Set(dialogue, FrameworkElement.MaxWidthProperty, double.PositiveInfinity);
        Set(dialogue, FrameworkElement.MaxHeightProperty, double.PositiveInfinity);
        Set(dialogue, Border.BackgroundProperty, Background(style));
        Set(dialogue, Border.CornerRadiusProperty, new CornerRadius(style.CornerRadius));
        Set(dialogue, Border.PaddingProperty, Padding(style));
        foreach (var target in new[] { speaker, text })
        {
            Set(target, TextBlock.FontFamilyProperty, new FontFamily(style.FontFamily));
            Set(target, TextBlock.FontSizeProperty, style.FontSize);
            Set(target, TextBlock.FontWeightProperty, Weight(style.FontWeight));
            Set(target, TextBlock.ForegroundProperty, ColorBrush(style.TextColor));
            Set(target, TextBlock.TextAlignmentProperty, ParseTextAlignment(style.TextAlignment));
        }
    }

    private void ApplyButton(Button button, GameplayUiStyle style, bool position)
    {
        if (position) ApplyGeometry(button, style, true);
        else
        {
            Set(button, FrameworkElement.WidthProperty, style.Width);
            Set(button, FrameworkElement.HeightProperty, style.Height);
            Set(button, UIElement.OpacityProperty, style.Opacity);
        }
        Set(button, Control.FontFamilyProperty, new FontFamily(style.FontFamily));
        Set(button, Control.FontSizeProperty, style.FontSize);
        Set(button, Control.FontWeightProperty, Weight(style.FontWeight));
        Set(button, Control.ForegroundProperty, ColorBrush(style.TextColor));
        Set(button, Control.BackgroundProperty, Background(style));
        Set(button, Control.PaddingProperty, Padding(style));
        Set(button, TextBlock.TextAlignmentProperty, ParseTextAlignment(style.TextAlignment));
        Set(button, Control.HorizontalContentAlignmentProperty, style.TextAlignment switch
        { "left" => HorizontalAlignment.Left, "justify" => HorizontalAlignment.Stretch, "right" => HorizontalAlignment.Right, _ => HorizontalAlignment.Center });
        Set(button, Control.VerticalContentAlignmentProperty, VerticalAlignment.Center);
        Set(button, Control.TemplateProperty, ButtonTemplate(style.CornerRadius));
        if (button.Content is TextBlock label)
        {
            Set(label, TextBlock.TextAlignmentProperty, ParseTextAlignment(style.TextAlignment));
            Set(label, TextBlock.FontFamilyProperty, new FontFamily(style.FontFamily));
            Set(label, TextBlock.FontSizeProperty, style.FontSize);
            Set(label, TextBlock.FontWeightProperty, Weight(style.FontWeight));
            Set(label, TextBlock.ForegroundProperty, ColorBrush(style.TextColor));
        }
    }

    private void ApplyGeometry(FrameworkElement target, GameplayUiStyle style, bool height)
    {
        if (ReferenceEquals(target.Parent, scene)) Set(target, Panel.ZIndexProperty, 10);
        Set(target, FrameworkElement.HorizontalAlignmentProperty, style.HorizontalAlignment switch
        { "right" => HorizontalAlignment.Right, "center" => HorizontalAlignment.Center, "stretch" => HorizontalAlignment.Stretch, _ => HorizontalAlignment.Left });
        Set(target, FrameworkElement.VerticalAlignmentProperty, style.VerticalAlignment switch
        { "bottom" => VerticalAlignment.Bottom, "center" => VerticalAlignment.Center, "stretch" => VerticalAlignment.Stretch, _ => VerticalAlignment.Top });
        Set(target, FrameworkElement.WidthProperty, style.HorizontalAlignment == "stretch" ? double.NaN : style.Width);
        if (height) Set(target, FrameworkElement.HeightProperty, style.VerticalAlignment == "stretch" ? double.NaN : style.Height);
        Set(target, FrameworkElement.MarginProperty, new Thickness(
            style.HorizontalAlignment is "left" or "center" or "stretch" ? style.X : 0,
            style.VerticalAlignment is "top" or "center" or "stretch" ? style.Y : 0,
            style.HorizontalAlignment is "right" or "stretch" ? style.X : 0,
            style.VerticalAlignment is "bottom" or "stretch" ? style.Y : 0));
        Set(target, UIElement.OpacityProperty, style.Opacity);
    }

    private void MoveToScene(FrameworkElement child, FrameworkElement? visibilitySource)
    {
        if (!MoveToPanel(child, scene)) return;
        Set(child, Panel.ZIndexProperty, 10);
        if (visibilitySource is not null)
        {
            Remember(child, UIElement.VisibilityProperty);
            BindingOperations.SetBinding(child, UIElement.VisibilityProperty, new Binding(nameof(UIElement.Visibility)) { Source = visibilitySource });
        }
    }

    private bool MoveToPanel(FrameworkElement child, Panel destination)
    {
        if (child.Parent is not DependencyObject parent || ReferenceEquals(parent, destination)) return false;
        int index = parent is Panel panel ? panel.Children.IndexOf(child) : 0;
        if (parent is Panel oldPanel) oldPanel.Children.Remove(child);
        else if (parent is Decorator decorator) decorator.Child = null;
        else throw new InvalidOperationException("Неподдерживаемый контейнер UI.");
        moved.Add((child, parent, index));
        destination.Children.Add(child);
        return true;
    }

    private void MoveChoicesAboveCenter(double width)
    {
        // The middle band centers the list at 41% of the viewport. The scroll area keeps
        // long lists above the standard dialogue box at every supported viewport size.
        var area = new Grid();
        foreach (int share in new[] { 20, 42, 38 })
            area.RowDefinitions.Add(new RowDefinition { Height = new GridLength(share, GridUnitType.Star) });
        Panel.SetZIndex(area, 10);
        foreach (var property in new[] { UIElement.VisibilityProperty, UIElement.OpacityProperty, UIElement.IsHitTestVisibleProperty })
            BindingOperations.SetBinding(area, property, new Binding(property.Name) { Source = dialogue });
        var host = new Grid();
        var scroll = new ScrollViewer
        {
            Content = host, Width = Math.Min(width, 960), Margin = new Thickness(28, 0, 28, 0),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Grid.SetRow(scroll, 1);
        area.Children.Add(scroll);
        choiceLayer.Children.Add(area);
        centeredChoiceArea = area;
        MoveToPanel(choices, host);
        Set(choices, FrameworkElement.MarginProperty, new Thickness(0));
    }

    private void Set(DependencyObject target, DependencyProperty property, object value)
    {
        Remember(target, property);
        target.SetValue(property, value);
    }

    private void Remember(DependencyObject target, DependencyProperty property)
    {
        if (!originals.TryGetValue(target, out var properties)) originals.Add(target, properties = []);
        if (!properties.ContainsKey(property)) properties.Add(property, target.ReadLocalValue(property));
    }

    private void Restore()
    {
        foreach (var item in moved.AsEnumerable().Reverse())
        {
            if (item.Child.Parent is Panel current) current.Children.Remove(item.Child);
            if (item.Parent is Panel panel) panel.Children.Insert(Math.Min(item.Index, panel.Children.Count), item.Child);
            else if (item.Parent is Decorator decorator) decorator.Child = item.Child;
        }
        moved.Clear();
        if (centeredChoiceArea is { } area)
        {
            choiceLayer.Children.Remove(area);
            centeredChoiceArea = null;
        }
        foreach (var (target, properties) in originals)
            foreach (var (property, value) in properties)
            {
                BindingOperations.ClearBinding(target, property);
                if (ReferenceEquals(value, DependencyProperty.UnsetValue)) target.ClearValue(property);
                else if (value is BindingExpression binding) BindingOperations.SetBinding(target, property, binding.ParentBinding);
                else target.SetValue(property, value);
            }
        originals.Clear();
    }

    private Brush Background(GameplayUiStyle style)
    {
        if (style.Texture is null) return ColorBrush(style.BackgroundColor);
        string path = ResourcePaths.Resolve(root, style.Texture);
        var image = assets.Load(path);
        var brush = new ImageBrush(image) { Stretch = Stretch.Fill }; brush.Freeze(); return brush;
    }

    private static Brush ColorBrush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); brush.Freeze(); return brush;
    }
    private static Thickness Padding(GameplayUiStyle style) => new(style.PaddingLeft, style.PaddingTop, style.PaddingRight, style.PaddingBottom);
    private static TextAlignment ParseTextAlignment(string value) => value switch
    { "center" => TextAlignment.Center, "right" => TextAlignment.Right, "justify" => TextAlignment.Justify, _ => TextAlignment.Left };
    private static FontWeight Weight(string value) => (FontWeight)new FontWeightConverter().ConvertFromString(value)!;

    private static ControlTemplate ButtonTemplate(double radius)
    {
        var border = new FrameworkElementFactory(typeof(Border), "ConfiguredButtonBorder");
        border.SetBinding(Border.BackgroundProperty, new Binding(nameof(Control.Background)) { RelativeSource = RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderBrushProperty, new Binding(nameof(Control.BorderBrush)) { RelativeSource = RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderThicknessProperty, new Binding(nameof(Control.BorderThickness)) { RelativeSource = RelativeSource.TemplatedParent });
        border.SetBinding(Border.PaddingProperty, new Binding(nameof(Control.Padding)) { RelativeSource = RelativeSource.TemplatedParent });
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetBinding(ContentPresenter.ContentProperty, new Binding(nameof(ContentControl.Content)) { RelativeSource = RelativeSource.TemplatedParent });
        content.SetBinding(ContentPresenter.ContentTemplateProperty, new Binding(nameof(ContentControl.ContentTemplate)) { RelativeSource = RelativeSource.TemplatedParent });
        content.SetBinding(FrameworkElement.HorizontalAlignmentProperty, new Binding(nameof(Control.HorizontalContentAlignment)) { RelativeSource = RelativeSource.TemplatedParent });
        content.SetBinding(FrameworkElement.VerticalAlignmentProperty, new Binding(nameof(Control.VerticalContentAlignment)) { RelativeSource = RelativeSource.TemplatedParent });
        border.AppendChild(content);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        foreach (var (property, value, opacity) in new[]
                 {
                     (UIElement.IsMouseOverProperty, true, .85),
                     (Button.IsPressedProperty, true, .7),
                     (UIElement.IsEnabledProperty, false, .4)
                 })
        {
            var trigger = new Trigger { Property = property, Value = value };
            trigger.Setters.Add(new Setter(UIElement.OpacityProperty, opacity, "ConfiguredButtonBorder"));
            template.Triggers.Add(trigger);
        }
        return template;
    }
}
