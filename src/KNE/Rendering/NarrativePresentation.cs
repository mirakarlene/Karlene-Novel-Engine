// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Runtime.CompilerServices;

namespace KNE;

internal static class NarrativePresentation
{
    private sealed class BrushesCache
    {
        public string? NameColor, TextColor;
        public Brush? NameBrush, TextBrush;
        public object? SpokenFrame;
    }
    private static readonly ConditionalWeakTable<TextBlock, BrushesCache> brushes = new();
    public static void Apply(TextBlock speaker, TextBlock text, EffectTextPresenter effects, StoryFrame story,
        GameTheme theme, SceneVisuals visuals, bool animate)
    {
        var style = visuals.UiConfigurations.LastOrDefault(item => item.Target == "dialogue")?.Style;
        var character = story.Character;
        string font = character?.FontFamily ?? style?.FontFamily ?? theme.FontFamily;
        if (speaker.FontFamily.Source != font || text.FontFamily.Source != font)
            speaker.FontFamily = text.FontFamily = new FontFamily(font);
        text.FontSize = character?.FontSize ?? style?.FontSize ?? theme.Dialogue.FontSize;
        speaker.FontSize = character?.FontSize ?? style?.FontSize ?? theme.Dialogue.SpeakerFontSize;
        var cache = brushes.GetOrCreateValue(text);
        string nameColor = story.SpeakerColorOverride ?? character?.NameColor ?? style?.TextColor ?? theme.Dialogue.SpeakerColor;
        string textColor = style?.TextColor ?? theme.Dialogue.TextColor;
        if (cache.NameColor != nameColor) { cache.NameColor = nameColor; cache.NameBrush = Brush(nameColor); }
        if (cache.TextColor != textColor) { cache.TextColor = textColor; cache.TextBrush = Brush(textColor); }
        speaker.Foreground = cache.NameBrush; text.Foreground = cache.TextBrush;
        speaker.TextAlignment = text.TextAlignment = (character?.TextAlignment ?? style?.TextAlignment) switch
        { "center" => TextAlignment.Center, "right" => TextAlignment.Right, "justify" => TextAlignment.Justify, _ => TextAlignment.Left };
        InlineTextPresentation.Apply(speaker, story.Speaker, ignoreInlineColor: story.SpeakerColorOverride != null);
        speaker.Visibility = story.Speaker.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        ApplyDialogueText(text, effects, story, animate);
    }

    internal static void ApplyDialogueText(TextBlock text, EffectTextPresenter effects, StoryFrame story, bool animate)
    {
        var cache = brushes.GetOrCreateValue(text);
        int? visible = null;
        if (story.Kind == "clear_text")
        {
            string[] elements = EffectTextPresenter.TextElements(InlineText.Parse(story.Text).Text);
            int count = Math.Clamp((int)Math.Ceiling(elements.Length * (1 - story.EraseProgress)), 0, elements.Length);
            visible = elements.Take(count).Sum(element => element.Length);
        }
        InlineTextPresentation.Apply(text, story.Text, visible, story.VisibleSuffix,
            preserveLayout: story.VisibleSuffix.HasValue || story.VisiblePrefix.HasValue, visiblePrefix: story.VisiblePrefix);
        bool continuation = story.PresentationId > 0 && Equals(cache.SpokenFrame, story.PresentationId);
        if (story.PresentationId > 0) cache.SpokenFrame = story.PresentationId;
        else if (story.Kind == "dialogue") cache.SpokenFrame = story.Identity;
        effects.PresentNarrative(text, story, animate, cache.SpokenFrame, continuation || story.Kind is "text_pause" or "clear_text");
    }

    private static Brush Brush(string value)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value)); brush.Freeze(); return brush;
    }
}
