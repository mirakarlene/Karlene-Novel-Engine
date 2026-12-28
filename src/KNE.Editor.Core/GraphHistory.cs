// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE.Editing;

// Layouts have a count limit only. Graph snapshots also have a UTF-16
// budget. Neither history owns the text editor's native undo stack.
public sealed class GraphHistory<T>(Func<T, long> bytes) : SnapshotHistory<T>(bytes, 16 * 1024 * 1024);

// Keep editor-only state out of the layout model shared with the player.
// Replacing the draft always replaces both stacks in a single assignment.
public sealed class LayoutDraft<TDocument>(TDocument document) : SnapshotHistory<string>(_ => 0, 0)
    where TDocument : class
{
    public TDocument Document { get; } = document;
}

/// <summary>One history per draft. The host chooses how to capture its document and selection.</summary>
public abstract class SnapshotHistory<T>
{
    private readonly Buffer undo;
    private readonly Buffer redo;
    private protected SnapshotHistory(Func<T, long> bytes, long budget)
    {
        undo = new(bytes, budget);
        redo = new(bytes, budget);
    }
    public IReadOnlyCollection<T> UndoSnapshots => undo.Items;
    public IReadOnlyCollection<T> RedoSnapshots => redo.Items;
    public long Revision { get; private set; }

    public void Remember(T before)
    {
        undo.Push(before);
        redo.Clear();
        Revision++;
    }

    public bool Undo(Func<T> capture, Action<T> restore) => Transfer(undo, redo, capture, restore);
    public bool Redo(Func<T> capture, Action<T> restore) => Transfer(redo, undo, capture, restore);

    private bool Transfer(Buffer from, Buffer to, Func<T> capture, Action<T> restore)
    {
        if (from.Items.First is not { } entry) return false;
        // A failed serialization or parse must leave both stacks intact.
        var current = capture();
        restore(entry.Value);
        from.Pop();
        to.Push(current);
        Revision++;
        return true;
    }

    // Track UTF-16 payload incrementally instead of rebuilding a stack on
    // every edit. Each direction keeps at least its most recent snapshot.
    private sealed class Buffer(Func<T, long> size, long budget)
    {
        public LinkedList<T> Items { get; } = new();
        private long used;

        public void Push(T snapshot)
        {
            used += size(snapshot);
            Items.AddFirst(snapshot);
            while (Items.Count > 1 && (Items.Count > 100 || used > budget))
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
