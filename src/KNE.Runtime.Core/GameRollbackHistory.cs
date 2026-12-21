// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

/// <summary>Bounded positions kept separately from the complete action log in each save.</summary>
public sealed class GameRollbackHistory<T>(int depth, Func<T, T> detach)
{
    private List<T> entries = [];

    public int Count => entries.Count;
    public void Clear() => entries.Clear();

    public void Push(T previous)
    {
        if (depth <= 0) return;
        // Never retain an older rollback tree or a copy of the full dialogue log.
        entries.Add(detach(previous));
        if (entries.Count > depth) entries.RemoveAt(0);
    }

    // The owner pops only after a successful restore. A failed attempt can be retried.
    public T Peek() => entries.Count == 0 ? throw new InvalidOperationException("История отката пуста.") : entries[^1];
    public void Pop()
    {
        _ = Peek();
        entries.RemoveAt(entries.Count - 1);
    }

    public T[] Snapshot() => entries.ToArray();

    public void Restore(IReadOnlyList<T>? positions)
    {
        // Prepare the replacement before clearing the current branch.
        entries = (positions ?? []).TakeLast(Math.Max(0, depth)).Select(detach).ToList();
    }
}
