// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using System.Text.Json;
using NLua;

namespace KNE.Player.Native;

internal sealed partial class StorySession
{
    // The slot and the command signature retain the authored frame. Resolve
    // the translation in this turn, before Lua mutates the next turn's state.
    internal StorySnapshot? Display { get; private set; }
    private readonly Dictionary<long, (DialogueHistoryEntry Original, DialogueHistoryEntry Display)> translated = [];

    private void Remember(string speaker, string text)
    {
        var entries = journal.Snapshot.Entries;
        if (entries.Count == 0) return;
        var line = entries[^1];
        translated[line.Id] = (line, line with
        {
            Speaker = InlineText.Parse(speaker).Text, Text = InlineText.Parse(text).Text
        });
        if (translated.Count > entries.Count)
            foreach (long id in translated.Keys.Where(id => id < entries[0].Id).ToArray()) translated.Remove(id);
    }

    internal DialogueJournalSnapshot? DisplayJournal()
    {
        if (Display == null || translated.Count == 0) return null;
        var log = journal.Snapshot;
        // A restored journal can contain abandoned branches with reused
        // positions. Never substitute by position alone.
        return log with { Entries = [.. log.Entries.Select(line =>
            translated.TryGetValue(line.Id, out var item) && item.Original == line ? item.Display : line)] };
    }

    private StorySnapshot Translate(StorySnapshot frame, LuaTable table)
    {
        InlineTextDocument Resolve(string text) => LuaInlineText.Resolve(machine!, text, visuals.Fonts.ContainsKey);
        string Label(string source, string fallback, string category = "Interface")
        {
            var value = project.Translate(language, category, source);
            return value == source ? fallback : InlineText.ToMarkup(Resolve(value));
        }
        try
        {
            if (frame.Kind == "dialogue" && table["source_text"] is string source)
            {
                var text = project.Translate(language, "Dialogue", source);
                if (text != source)
                {
                    if (LuaInlineText.TranslatePage(table, source, text, Resolve, frame.Text,
                        frame.VisiblePrefix, frame.VisibleSuffix, frame.Reveal) is not { } page) return frame;
                    frame = frame with { Text = page.Text, VisiblePrefix = page.Prefix, VisibleSuffix = page.Suffix, Reveal = page.Reveal };
                }
                return table["source_speaker"] is string speaker
                    ? frame with { Speaker = Label(speaker, frame.Speaker, "Other") } : frame;
            }
            if (frame.Kind == "choice")
            {
                var request = table["source_choice"] is string json ? JsonSerializer.Deserialize<ChoiceRequest>(json, Settings) : null;
                using var raw = table["source_options"] as LuaTable;
                var options = frame.Options.Select((option, i) =>
                    Label(request?.Options[i].Text ?? raw?[i + 1] as string ?? option, option)).ToImmutableArray();
                return frame with
                {
                    Text = Label(request?.Prompt ?? table["source_text"] as string ?? frame.Text, frame.Text),
                    Options = options,
                    ChoiceOptions = frame.ChoiceOptions is { } states
                        ? [.. states.Select((c, i) => c with { Text = options[i] })] : null
                };
            }
            if (frame.Input is { } input)
            {
                var translatedInput = input with
                {
                    Prompt = Label(input.Prompt, input.Prompt), Placeholder = Label(input.Placeholder, input.Placeholder),
                    FailureMessage = Label(input.FailureMessage, input.FailureMessage)
                };
                return frame with { Text = translatedInput.Prompt, Input = translatedInput };
            }
        }
        catch (Exception error) when (error is InvalidDataException or ArgumentException or JsonException)
        {
            // Invalid localization must not change the execution path.
        }
        return frame;
    }
}
