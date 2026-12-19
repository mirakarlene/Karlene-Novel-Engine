// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json.Serialization;

namespace KNE;


/// <summary>Resolved original-index option state, frozen for this presentation.</summary>
public sealed record ChoiceOptionState(string Text, bool IsEnabled, string Effect = "dim", string Hint = "", string HintPlacement = "side");

/// <summary>Remaining authoritative scene time; the player UI only displays this state.</summary>
public sealed record ChoiceTimerState(double Seconds, double RemainingSeconds, string Display);

/// <summary>Configuration accepted by kne_choice; labels and predicates are never Lua source.</summary>
public sealed record ChoiceRequest
{
    /// <summary>Question shown above the options.</summary>
    public string Prompt { get; init; } = "";
    /// <summary>Original-order answers and optional predicates.</summary>
    public IReadOnlyList<ChoiceRequestOption> Options { get; init; } = [];
    /// <summary>Optional countdown; null waits for explicit player selection.</summary>
    public ChoiceSettings? Timer { get; init; }
    /// <summary>Null uses the layout of older graphs and scripted choices.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ChoicePlacement? Placement { get; init; }
    /// <summary>Null keeps the alignment from the existing button style.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ChoiceTextAlignment? TextAlignment { get; init; }

    /// <summary>Validates all options and the optional countdown before resolving predicates.</summary>
    public void Validate()
    {
        if (Prompt == null || Prompt.Length > 16000 || Options == null || Options.Count is < 1 or > 20 ||
            Options.Any(o => o?.Text == null || o.Text.Length > 16000))
            throw new ArgumentException("Выбор требует от 1 до 20 строк ответа и текст до 16000 символов.");
        if (Placement is { } placement && !Enum.IsDefined(placement)) throw new ArgumentException("Неизвестное расположение ответов.");
        if (TextAlignment is { } alignment && !Enum.IsDefined(alignment)) throw new ArgumentException("Неизвестное центрирование текста ответа.");
        Timer?.Validate(Options.Count);
        foreach (var option in Options) option.Lock?.Validate();
    }
}

/// <summary>A label and optional lock predicate for the extended choice API.</summary>
public sealed record ChoiceRequestOption(string Text, OptionLockSettings? Lock = null);
