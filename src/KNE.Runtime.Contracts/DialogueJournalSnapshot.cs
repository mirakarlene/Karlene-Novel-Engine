// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

/// <summary>A line or chosen answer retained for display in the game's history.</summary>
public sealed record DialogueHistoryEntry(long Id, string Speaker, string Text, bool Choice, bool RolledBack = false);

/// <summary>The active position and configured size of the journal at a checkpoint.</summary>
public sealed record DialogueJournalPosition(long Id, int Limit);

/// <summary>The saved journal includes entries from branches the player rolled back.</summary>
public sealed record DialogueJournalSnapshot(DialogueJournalPosition Position, long LastId, IReadOnlyList<DialogueHistoryEntry> Entries)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public int Limit => Position.Limit;
}
