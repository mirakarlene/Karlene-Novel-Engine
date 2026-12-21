// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

/// <summary>Counts completed player actions only. The caller owns slot I/O.</summary>
public sealed class GameAutosavePolicy
{
    private int actions;

    public void Reset() => actions = 0;

    public bool Completed(bool enabled, string interval, int every, string previousKind)
    {
        if (!enabled) return false;
        actions++;
        return interval switch
        {
            "choice" => previousKind == "choice",
            "actions" => actions % every == 0,
            _ => previousKind == "dialogue"
        };
    }
}
