// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE.Editing;

/// <summary>One history per draft. The host chooses how to capture its document and selection.</summary>
public sealed class GraphHistory<T>(Func<T, long> bytes)
{
    private readonly Buffer undo = new(bytes);
    private readonly Buffer redo = new(bytes);
    public IReadOnlyCollection<T> UndoSnapshots => undo.Items;
    public IReadOnlyCollection<T> RedoSnapshots => redo.Items;

    public void Remember(T before)
    {
        undo.Push(before);
        redo.Clear();
    }

    public bool Undo(Func<T> capture, Action<T> restore) => Transfer(undo, redo, capture, restore);
    public bool Redo(Func<T> capture, Action<T> restore) => Transfer(redo, undo, capture, restore);

    private static bool Transfer(Buffer from, Buffer to, Func<T> capture, Action<T> restore)
    {
        if (from.Items.First is not { } entry) return false;
        // A failed serialization or parse must leave both stacks intact.
        var current = capture();
        restore(entry.Value);
        from.Pop();
        to.Push(current);
        return true;
    }

    // Track UTF-16 payload incrementally instead of rebuilding a stack on
    // every edit. Each direction keeps at least its most recent snapshot.
    private sealed class Buffer(Func<T, long> size)
    {
        public LinkedList<T> Items { get; } = new();
        private long used;

        public void Push(T snapshot)
        {
            used += size(snapshot);
            Items.AddFirst(snapshot);
            while (Items.Count > 1 && (Items.Count > 100 || used > 16 * 1024 * 1024))
            {
                used -= size(Items.Last!.Value);
                Items.RemoveLast();
            }
        }

        public void Pop()
        {
            used -= size(Items.First!.Value);
            Items.RemoveFirst();
        }

        public void Clear()
        {
            Items.Clear();
            used = 0;
        }
    }
}
