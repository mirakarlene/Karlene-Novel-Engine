// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json;

namespace KNE;

public static class StorySignature
{
    // Presentation identities may be assigned/reused after an edit; version-1 saves compare the original visible fields.
    public static string For(StorySnapshot frame)
    {
        var text = frame.EndAction == "menu" ? "История завершена." : frame.Text;
        string original = JsonSerializer.Serialize(new { frame.Kind, frame.Speaker, Text = text, frame.Options, frame.Completed });
        if (frame.WaitForKey) original += "|inline-key";
        if (frame.Kind == "choice" && frame.ChoicePlacement is { } placement) original += "|choice-" + placement;
        if (frame.Kind == "choice" && frame.ChoiceTextAlignment is { } alignment) original += "|choice-text-" + alignment;
        if (frame.Character is null && frame.TextEffect is null && frame.RemainingSeconds is null && frame.IsSkippable && frame.EraseProgress == 0 && frame.Input is null && frame.ChoiceOptions is null && frame.ChoiceTimer is null && frame.VisibleSuffix is null && frame.VisiblePrefix is null) return original;
        string narrative = original + JsonSerializer.Serialize(new { frame.Character, frame.TextEffect, frame.RemainingSeconds, frame.IsSkippable, frame.EraseProgress });
        if (frame.Input != null) narrative += JsonSerializer.Serialize(new { frame.Input, frame.InputFeedback });
        if (frame.VisibleSuffix != null) narrative += JsonSerializer.Serialize(frame.VisibleSuffix);
        if (frame.VisiblePrefix != null) narrative += JsonSerializer.Serialize(frame.VisiblePrefix);
        return frame.ChoiceOptions is null && frame.ChoiceTimer is null ? narrative : narrative + JsonSerializer.Serialize(new { frame.ChoiceOptions, frame.ChoiceTimer });
    }
}
