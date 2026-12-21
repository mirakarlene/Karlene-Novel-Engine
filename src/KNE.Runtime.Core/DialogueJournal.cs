// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using static KNE.DialogueJournalRules;

namespace KNE;

public static class DialogueJournalOperations
{
    public static DialogueJournalSnapshot Rewind(this DialogueJournalSnapshot snapshot, DialogueJournalPosition position) =>
        new(position, Math.Max(snapshot.LastId, position.Id), snapshot.Entries
            .TakeLast(position.Limit)
            .Select(entry => entry.Id > position.Id ? entry with { RolledBack = true } : entry)
            .ToImmutableArray());
}

public sealed class DialogueJournal
{
    private readonly List<DialogueHistoryEntry> entries = [];
    private int limit = DefaultLimit;
    private long lastId, position;
    private int characters;
    private DialogueJournalSnapshot? snapshot;

    public DialogueJournalSnapshot Snapshot => snapshot ??= new(new(position, limit), lastId, entries.ToImmutableArray());

    public void SetLimit(int size)
    {
        ValidateLimit(size);
        if (limit == size) return;
        limit = size;
        Trim();
        snapshot = null;
    }

    public void Record(string speaker, string text, bool choice, bool sameLine = false)
    {
        if (limit == 0 || string.IsNullOrEmpty(text)) return;
        if (speaker.Length > MaxText) speaker = speaker[..MaxText];
        if (text.Length > MaxText) text = text[..MaxText];
        if (sameLine)
        {
            int index = entries.FindLastIndex(entry => entry.Id == position && !entry.Choice && !entry.RolledBack);
            if (index < 0 || entries[index].Text == text && entries[index].Speaker == speaker) return;
            characters -= entries[index].Speaker.Length + entries[index].Text.Length;
            entries[index] = entries[index] with { Speaker = speaker, Text = text };
        }
        else
        {
            position = ++lastId;
            entries.Add(new(position, speaker, text, choice));
        }
        characters += speaker.Length + text.Length;
        Trim();
        snapshot = null;
    }

    public void Restore(DialogueJournalSnapshot value)
    {
        value.Validate();
        entries.Clear();
        entries.AddRange(value.Entries);
        limit = value.Limit;
        position = value.Position.Id;
        lastId = value.LastId;
        characters = entries.Sum(entry => entry.Speaker.Length + entry.Text.Length);
        snapshot = null;
    }

    private void Trim()
    {
        int remove = 0;
        while (entries.Count - remove > limit || characters > MaxCharacters)
        {
            var entry = entries[remove++];
            characters -= entry.Speaker.Length + entry.Text.Length;
        }
        if (remove > 0) entries.RemoveRange(0, remove);
    }
}
