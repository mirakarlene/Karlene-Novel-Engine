// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

/// <summary>Resolved original-index option state, frozen for this presentation.</summary>
public sealed record ChoiceOptionState(string Text, bool IsEnabled, string Effect = "dim", string Hint = "", string HintPlacement = "side");

/// <summary>Remaining authoritative scene time; the player UI only displays this state.</summary>
public sealed record ChoiceTimerState(double Seconds, double RemainingSeconds, string Display);
