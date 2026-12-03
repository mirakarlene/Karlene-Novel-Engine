// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace KNE;

internal static partial class InlineTextPresentation
{
    private static readonly FontFamily Monospace = new("Consolas");
    private static readonly DependencyProperty LinkHandlerProperty = DependencyProperty.RegisterAttached(
        "LinkHandler", typeof(Func<Uri, Task>), typeof(InlineTextPresentation),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));

    internal static void SetLinkHandler(DependencyObject target, Func<Uri, Task> handler) => target.SetValue(LinkHandlerProperty, handler);

    private sealed record InlineParagraph(string? Alignment, double? LineHeight, double Indent, double Left, double Right, bool Quote)
    {
        internal static InlineParagraph? From(InlineTextStyle? style) => style is null or
            { Alignment: null, LineHeight: null, Indent: null, MarginLeft: null, MarginRight: null, Blockquote: false }
            ? null : new(style.Alignment, style.LineHeight, style.Indent ?? 0, style.MarginLeft ?? 0, style.MarginRight ?? 0, style.Blockquote);
    }

    private static TextBlock CreateParagraph(TextBlock owner, InlineParagraph layout)
    {
        var paragraph = new TextBlock
        {
            TextWrapping = owner.TextWrapping,
            TextAlignment = layout.Alignment switch
            {
                "center" => TextAlignment.Center, "right" => TextAlignment.Right, "justify" => TextAlignment.Justify,
                "left" => TextAlignment.Left, _ => owner.TextAlignment
            }
        };
        if (layout.LineHeight is double height)
        {
            paragraph.LineHeight = owner.FontSize * owner.FontFamily.LineSpacing * height / 100;
            paragraph.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        }
        if (layout.Indent > 0) paragraph.Inlines.Add(new InlineUIContainer(new Border { Width = layout.Indent }));
        var panel = new Border
        {
            Padding = new Thickness(layout.Left + (layout.Quote ? 12 : 0), 0, layout.Right, 0),
            BorderThickness = layout.Quote ? new Thickness(2, 0, 0, 0) : new Thickness(0),
            BorderBrush = owner.Foreground,
            Child = paragraph
        };
        panel.SetBinding(FrameworkElement.WidthProperty, new Binding(nameof(FrameworkElement.ActualWidth)) { Source = owner });
        owner.Inlines.Add(new InlineUIContainer(panel));
        return paragraph;
    }

    private static Inline FormatRun(TextBlock owner, Run run, InlineTextStyle style, bool visible)
    {
        if (style.Strike) run.TextDecorations = TextDecorations.Strikethrough;
        if (style.SmallCaps) Typography.SetCapitals(run, FontCapitals.SmallCaps);
        if (style.Monospace) run.FontFamily = Monospace;
        if (style.Language != null) run.Language = XmlLanguage.GetLanguage(style.Language);
        if (style.Direction != null) run.FlowDirection = style.Direction == "rtl" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        Inline content = run;
        if (style is not { Opacity: null, Rotate: null, Scale: null, LetterSpacing: null, Tooltip: null, Spoiler: null,
            Shadow: false, Glow: false, Outline: false, Ruby: null, Phonetic: null })
            content = new InlineUIContainer(Decorate(owner, run, style, visible)) { BaselineAlignment = BaselineAlignment.Center };
        if (!visible || style.Link == null) return content;

        var link = new Hyperlink(content) { NavigateUri = new Uri(style.Link) };
        link.RequestNavigate += async (_, args) =>
        {
            args.Handled = true;
            if (owner.GetValue(LinkHandlerProperty) is Func<Uri, Task> handler) await handler(args.Uri);
        };
        return link;
    }

    private static FrameworkElement Decorate(TextBlock owner, Run run, InlineTextStyle style, bool visible)
    {
        string text = run.Text;
        var face = new Typeface(Setting(TextElement.FontFamilyProperty, owner.FontFamily),
            Setting(TextElement.FontStyleProperty, owner.FontStyle), Setting(TextElement.FontWeightProperty, owner.FontWeight),
            Setting(TextElement.FontStretchProperty, owner.FontStretch));
        Brush ink = Setting(TextElement.ForegroundProperty, owner.Foreground);
        double size = Setting(TextElement.FontSizeProperty, owner.FontSize);
        var label = new TextBlock
        {
            FontFamily = face.FontFamily, FontStyle = face.Style, FontWeight = face.Weight, FontStretch = face.Stretch,
            FontSize = size, Foreground = ink, TextWrapping = owner.TextWrapping, TextDecorations = run.TextDecorations,
            FlowDirection = Setting(FrameworkElement.FlowDirectionProperty, owner.FlowDirection),
            Language = Setting(FrameworkElement.LanguageProperty, owner.Language)
        };
        label.SetBinding(FrameworkElement.MaxWidthProperty, new Binding(nameof(FrameworkElement.ActualWidth)) { Source = owner });
        if (style.SmallCaps) Typography.SetCapitals(label, FontCapitals.SmallCaps);
        if (style.LetterSpacing is double spacing)
        {
            // Text elements keep combining marks and emoji sequences together.
            int[] elements = [.. StringInfo.ParseCombiningCharacters(text), text.Length];
            for (int i = 0; i + 1 < elements.Length; i++)
            {
                string character = text[elements[i]..elements[i + 1]];
                if (character == "\n") { label.Inlines.Add(new LineBreak()); continue; }
                var glyph = new TextBlock { Text = character, Margin = new Thickness(0, 0, i + 2 < elements.Length ? spacing : 0, 0) };
                label.Inlines.Add(new InlineUIContainer(glyph));
            }
        }
        else label.Text = text;

        FrameworkElement body = style.Outline && style.LetterSpacing == null && style.Spoiler == null
            ? new OutlinedText(label, text) : label;
        if (style.Shadow)
            body = new Border { Child = body, Effect = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 2, Opacity = .8 } };
        if (style.Glow)
            body = new Border { Child = body, Effect = new DropShadowEffect { Color = Colors.White, BlurRadius = 12, ShadowDepth = 0, Opacity = .65 } };
        if (style.Ruby != null || style.Phonetic != null)
        {
            var annotation = new StackPanel();
            if (style.Ruby != null) annotation.Children.Add(Annotation(style.Ruby));
            annotation.Children.Add(body);
            if (style.Phonetic != null) annotation.Children.Add(Annotation(style.Phonetic));
            body = annotation;
        }
        var wrapper = new Border { Child = body, Opacity = visible ? style.Opacity ?? 1 : 0, IsHitTestVisible = visible };
        if (style.Rotate != null || style.Scale != null)
        {
            double scale = style.Scale ?? 1;
            wrapper.LayoutTransform = new TransformGroup
            {
                Children = new TransformCollection { new ScaleTransform(scale, scale), new RotateTransform(style.Rotate ?? 0) }
            };
        }
        if (visible && style.Spoiler != null) ApplySpoiler(wrapper, label, style.Spoiler, text);
        if (visible && style.Tooltip != null)
        {
            var hint = new ToolTip { Content = style.Tooltip, Placement = PlacementMode.Relative, PlacementTarget = wrapper };
            wrapper.ToolTip = hint;
            wrapper.MouseMove += (_, args) =>
            {
                Point point = args.GetPosition(wrapper);
                hint.HorizontalOffset = point.X + 12;
                hint.VerticalOffset = point.Y + 16;
            };
        }
        return wrapper;

        T Setting<T>(DependencyProperty property, T fallback) => run.ReadLocalValue(property) is T value ? value : fallback;
        TextBlock Annotation(string value) => new()
        {
            Text = value, FontSize = Math.Max(6, size * .5), TextAlignment = TextAlignment.Center
        };
    }

    private static void ApplySpoiler(Border wrapper, TextBlock label, string mode, string text)
    {
        Brush? background = label.Background;
        var decorations = label.TextDecorations;
        var source = label.Inlines.ToArray();
        string mask = string.Concat(StringInfo.GetTextElementEnumerator(text).AsTextElements().Select((item, index) =>
            string.IsNullOrWhiteSpace(item) ? item : mode == "garble" ? "§#%&?×"[(int)((uint)HashCode.Combine(text, index) % 6)].ToString() : "×"));
        wrapper.Focusable = true;
        void SetVisible()
        {
            bool shown = wrapper.IsMouseOver || wrapper.IsKeyboardFocusWithin;
            AutomationProperties.SetName(wrapper, shown ? text : "Скрытый текст");
            label.Background = shown || mode != "dark" ? background : label.Foreground;
            label.Effect = shown || mode != "blur" ? null : new BlurEffect { Radius = 9 };
            label.TextDecorations = shown || mode != "strike" ? decorations : TextDecorations.Strikethrough;
            if (mode is "strike" or "garble")
            {
                label.Inlines.Clear();
                if (shown) label.Inlines.AddRange(source); else label.Text = mask;
            }
        }
        wrapper.MouseEnter += (_, _) => SetVisible();
        wrapper.MouseLeave += (_, _) => SetVisible();
        wrapper.IsKeyboardFocusWithinChanged += (_, _) => SetVisible();
        SetVisible();
    }

    private static IEnumerable<string> AsTextElements(this TextElementEnumerator elements)
    {
        while (elements.MoveNext()) yield return elements.GetTextElement();
    }

    private sealed class OutlinedText(TextBlock label, string text) : FrameworkElement
    {
        private FormattedText? glyphs;
        protected override Size MeasureOverride(Size availableSize)
        {
            var face = new Typeface(label.FontFamily, label.FontStyle, label.FontWeight, label.FontStretch);
            glyphs = new FormattedText(text, label.Language.GetEquivalentCulture(), label.FlowDirection, face,
                label.FontSize, label.Foreground, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            if (double.IsFinite(availableSize.Width)) glyphs.MaxTextWidth = Math.Max(1, availableSize.Width);
            return new Size(glyphs.WidthIncludingTrailingWhitespace + 2, glyphs.Height + 2);
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (glyphs == null) return;
            dc.DrawGeometry(label.Foreground, new Pen(Brushes.Black, 1.5), glyphs.BuildGeometry(new Point(1, 1)));
        }
    }
}
