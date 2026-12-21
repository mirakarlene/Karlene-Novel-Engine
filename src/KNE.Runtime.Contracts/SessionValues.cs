// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json;

namespace KNE;

public sealed record RuntimeWindowSettings(string Title, int Width, int Height, string Background);
public sealed record SystemReplayEntry(string Operation, JsonElement Arguments, JsonElement Value, string? Error);

/// <summary>Input is offered to plugins before the engine. Mark Handled to consume it.</summary>
public sealed class PluginInput(string kind, string key, double x = 0, double y = 0)
{
    public string Kind { get; } = kind;
    public string Key { get; } = key;
    public double X { get; } = x;
    public double Y { get; } = y;
    public bool Handled { get; set; }
}

/// <summary>Resolved original-index option state, frozen for this presentation.</summary>
public sealed record ChoiceOptionState(string Text, bool IsEnabled, string Effect = "dim", string Hint = "", string HintPlacement = "side");

/// <summary>Remaining authoritative scene time; the player UI only displays this state.</summary>
public sealed record ChoiceTimerState(double Seconds, double RemainingSeconds, string Display);

/// <summary>Timing of a text fragment in Unicode text elements.</summary>
public sealed record DialogueReveal(int First, int Last, double Duration, bool FromEnd = true)
{
    public int VisibleAt(double remaining)
    {
        double progress = Math.Clamp(1 - remaining / Duration, 0, 1);
        return First + (int)Math.Floor(progress * (Last - First));
    }
}
