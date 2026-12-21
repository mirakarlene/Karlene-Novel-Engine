// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

// Slots, IPC and the mutable journal must agree on the accepted data before
// replacing any current history. This check never advances the cursor.
public static class DialogueJournalRules
{
    public const int DefaultLimit = CommandDefaults.HistoryLimit;
    public const int MaximumLimit = CommandDefaults.MaximumHistory;
    public const int MaxText = 32_768;
    public const int MaxCharacters = 350_000;
    public static int ValidateLimit(double limit)
    {
        if (!double.IsFinite(limit) || limit < 0 || limit > MaximumLimit || limit != Math.Truncate(limit))
            throw new InvalidDataException($"Размер истории: целое число от 0 до {MaximumLimit}.");
        return (int)limit;
    }

    public static void Validate(this DialogueJournalPosition position)
    {
        ValidateLimit(position.Limit);
        if (position.Id < 0) throw new InvalidDataException("Некорректная позиция истории реплик.");
    }

    public static void Validate(this DialogueJournalSnapshot snapshot)
    {
        var (position, lastId, entries) = snapshot;
        if (position is null || position.Id < 0 || position.Id > lastId || entries is null ||
            entries.Count > ValidateLimit(position.Limit))
            throw new InvalidDataException("Повреждена история реплик сохранения.");
        long prior = 0;
        long characters = 0;
        foreach (var entry in entries)
        {
            if (entry == null || entry.Id <= prior || entry.Id > lastId || entry.Speaker == null || entry.Text == null ||
                entry.Speaker.Length > MaxText || entry.Text.Length > MaxText ||
                !entry.RolledBack && entry.Id > position.Id)
                throw new InvalidDataException("Повреждена запись истории реплик.");
            prior = entry.Id;
            characters += entry.Speaker.Length + entry.Text.Length;
        }
        if (characters > MaxCharacters)
            throw new InvalidDataException("История реплик слишком велика.");
    }
}
