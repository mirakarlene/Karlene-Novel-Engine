// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using System.Text.Json;
using NLua;

namespace KNE;

public sealed partial class LuaRuntime
{
    private string? presentationLanguage;
    private ProjectTranslations translations = ProjectTranslations.Empty;
    internal StoryFrame DisplayStory
    {
        get
        {
            var frame = Story;
            if (frame.Localized is not { } display) return frame;
            return frame with
            {
                Text = display.Text, Speaker = display.Speaker, Character = display.Character,
                VisiblePrefix = display.VisiblePrefix, VisibleSuffix = display.VisibleSuffix, Reveal = display.Reveal,
                Options = display.Options, ChoiceOptions = display.ChoiceOptions, Input = display.Input,
                InputFeedback = frame.InputFeedback.Length > 0 && display.Input != null ? display.Input.FailureMessage : frame.InputFeedback
            };
        }
    }

    internal void SetPresentationLanguage(string? code)
    {
        if (presentationLanguage == code) return;
        presentationLanguage = code;
        try { translations = ProjectTranslations.Load(project, code); }
        catch (Exception error) when (error is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            translations = ProjectTranslations.Empty;
            PrintToUI("Перевод не загружен: " + error.Message);
        }
    }

    private string TranslateMarkup(GameTextCategory category, string source, string original)
    {
        string translated = translations.Translate(category, source);
        if (translated == source) return original;
        try { return InlineText.ToMarkup(ResolveInline(translated)); }
        catch (InvalidDataException) { return original; }
    }

    private InlineTextDocument ResolveLocalizedInline(GameTextCategory category, string source)
    {
        string translated = translations.Translate(category, source);
        if (translated != source)
        {
            try { return ResolveInline(translated); }
            catch (InvalidDataException) { }
        }
        return ResolveInline(source);
    }

    private StoryFrame LocalizeFrame(StoryFrame frame, LuaTable value)
    {
        if (translations.Values.Count == 0) return frame;
        StoryFrame display = frame;
        try
        {
            if (frame.Kind == "dialogue" && value["source_text"] is string source)
            {
                if (value["source_speaker"] is string speaker)
                {
                    string label = TranslateMarkup(GameTextCategory.Other, speaker, frame.Speaker);
                    display = display with { Speaker = label, Character = frame.Character == null ? null : frame.Character with { Name = label } };
                }

                string text = translations.Translate(GameTextCategory.Dialogue, source);
                if (text != source)
                {
                    if (LuaInlineText.TranslatePage(value, source, text, ResolveInline, frame.Text,
                        frame.VisiblePrefix, frame.VisibleSuffix, frame.Reveal) is not { } page) return frame;
                    display = display with { Text = page.Text, VisiblePrefix = page.Prefix, VisibleSuffix = page.Suffix, Reveal = page.Reveal };
                }
            }
            else if (frame.Kind == "choice")
            {
                if (value["source_choice"] is string json && frame.ChoiceOptions is { } states)
                {
                    var request = ReadNarrative<ChoiceRequest>(json);
                    var choices = states.Select((choice, index) => choice with
                    {
                        Text = TranslateMarkup(GameTextCategory.Interface, request.Options[index].Text, choice.Text),
                        Hint = request.Options[index].Lock is { ShowHint: true } rules
                            ? TranslateMarkup(GameTextCategory.Interface, rules.Hint, choice.Hint) : choice.Hint
                    }).ToArray();
                    display = frame with { Text = TranslateMarkup(GameTextCategory.Interface, request.Prompt, frame.Text),
                        Options = choices.Select(choice => choice.Text).ToArray(), ChoiceOptions = choices };
                }
                else if (value["source_text"] is string prompt)
                {
                    using var raw = value["source_options"] as LuaTable;
                    display = frame with
                    {
                        Text = TranslateMarkup(GameTextCategory.Interface, prompt, frame.Text),
                        Options = frame.Options.Select((option, index) => raw?[index + 1] is string text
                            ? TranslateMarkup(GameTextCategory.Interface, text, option) : option).ToArray()
                    };
                }
            }
            else if (frame.Input is { } input && value["source_input"] is string json)
            {
                var request = ReadNarrative<TextInputSettings>(json);
                display = frame with { Input = input with
                {
                    Prompt = TranslateMarkup(GameTextCategory.Interface, request.Prompt, input.Prompt),
                    Placeholder = TranslateMarkup(GameTextCategory.Interface, request.Placeholder, input.Placeholder),
                    FailureMessage = TranslateMarkup(GameTextCategory.Interface, request.FailureMessage, input.FailureMessage)
                } };
            }
        }
        catch (Exception error) when (error is InvalidDataException or ArgumentException or JsonException)
        {
            PrintToUI("Строка перевода пропущена: " + error.Message);
            return frame;
        }
        return ReferenceEquals(frame, display) ? frame : frame with { Localized = display };
    }
}
