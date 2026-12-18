// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

/// <summary>The visible checkpoint of a suspended scene.</summary>
public sealed record StoryFrame(string Kind, string Speaker, string Text, IReadOnlyList<string> Options)
{
    // The worker sends this view to the player. Replays and save signatures use the authored frame.
    internal StoryFrame? Localized { get; init; }
    public FrameIdentity? Identity { get; init; }
    /// <summary>Currently armed, scene-scoped input subscriptions.</summary>
    public IReadOnlyList<TriggerSettings> Triggers { get; init; } = [];
    /// <summary>Deterministic occurrence of the displayed dialogue, independent of its source block identity.</summary>
    public long PresentationId { get; init; }
    public bool HasBackgroundTasks { get; init; }
    public bool NeedsTick => Kind == "wait" || HasBackgroundTasks || RemainingSeconds.HasValue || ChoiceTimer != null;
    /// <summary>Original-index resolved option states; null keeps the legacy enabled-choice behavior.</summary>
    public IReadOnlyList<ChoiceOptionState>? ChoiceOptions { get; init; }
    /// <summary>Authoritative countdown of the visible timed choice.</summary>
    public ChoiceTimerState? ChoiceTimer { get; init; }
    /// <summary>Answer placement selected for this frame; null preserves the legacy layout.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ChoicePlacement? ChoicePlacement { get; init; }
    /// <summary>Explicit answer text alignment for this frame; null preserves the existing style.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ChoiceTextAlignment? ChoiceTextAlignment { get; init; }
    public CharacterProfile? Character { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SpeakerColorOverride { get; init; }
    public TextEffectSettings? TextEffect { get; init; }
    /// <summary>Configuration of the currently pending player-input request.</summary>
    public TextInputSettings? Input { get; init; }
    /// <summary>Feedback for an invalid answer without an error continuation.</summary>
    public string InputFeedback { get; init; } = "";
    public double? RemainingSeconds { get; init; }
    public bool IsSkippable { get; init; } = true;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool WaitForKey { get; init; }
    public double EraseProgress { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? VisibleSuffix { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? VisiblePrefix { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DialogueReveal? Reveal { get; init; }
    public bool CanAdvance => Kind == "preview" || (Kind is "dialogue" or "text_pause" && IsSkippable);
    public string? EndAction { get; init; }
    public string? EndScreen { get; init; }
    public static StoryFrame Empty { get; } = new("idle", "", "", Array.Empty<string>());
    public bool Completed => Kind == "completed";
}

/// <summary>Timing of a text fragment in Unicode text elements.</summary>
public sealed record DialogueReveal(int First, int Last, double Duration, bool FromEnd = true)
{
    internal int VisibleAt(double remaining)
    {
        double progress = Math.Clamp(1 - remaining / Duration, 0, 1);
        return First + (int)Math.Floor(progress * (Last - First));
    }
}
