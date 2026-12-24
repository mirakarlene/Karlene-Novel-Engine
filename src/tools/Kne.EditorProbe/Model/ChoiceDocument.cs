// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;

namespace Kne.EditorProbe;

// Keys live only in this editing session. Saving still uses the original
// .knegraph array and zero-based port indices. Duplicate captions are valid.
internal sealed record Answer(int Key, string Text, string? Target, int Input);
internal abstract record Change
{
    internal sealed record Rename(int Key, string Text) : Change;
    internal sealed record Move(int Key, int Onto) : Change;
    internal sealed record Remove(int Key) : Change;
    internal sealed record Undo : Change;
}

internal sealed class ChoiceDocument
{
    private sealed record Entry(int Key, GraphOption Option, string Caption, int Input);
    private sealed record Snapshot(Entry[] Entries, ChoiceSettings? Timer, int Selection);
    private readonly Stack<Snapshot> history = new();
    private readonly Dictionary<GraphOption,int> keys = new();
    internal GraphDocument Graph { get; }
    internal GraphNode Choice { get; }
    internal int Selection { get; private set; }
    internal int Revision { get; private set; }
    internal event Action? Changed;
    internal int Listeners => Changed?.GetInvocationList().Length ?? 0;

    internal ChoiceDocument(GraphDocument graph)
    {
        Graph = graph;
        Choice = graph.Nodes.Single(n=>n.Kind is ScriptNodeKind.Choice or ScriptNodeKind.TimedChoice);
        foreach (var option in Choice.Options) keys.Add(option,keys.Count+1);
        Selection = keys[Choice.Options[0]];
    }

    internal Answer[] Read() => Choice.Options.Select((o,i) =>
        new Answer(keys[o],o.Text,o.Target,Choice.TargetInput(i))).ToArray();

    internal bool Apply(Change change)
    {
        if (change is Change.Undo)
        {
            if (!history.TryPop(out var previous)) return false;
            Restore(previous);
        }
        else
        {
            var entries = Choice.Options.Select((o,i) => new Entry(keys[o],o,o.Text,Choice.TargetInput(i))).ToList();
            int Find(int key) => entries.FindIndex(e=>e.Key==key);
            int key = change switch
            {
                Change.Move m => m.Key, Change.Rename r => r.Key, Change.Remove d => d.Key,
                _ => throw new ArgumentOutOfRangeException(nameof(change))
            };
            int from = Find(key);
            if (from<0) return false;
            var before = new Snapshot(entries.ToArray(),Choice.ChoiceSettings,key);
            var timer = before.Timer;
            int selected = key;
            if (change is Change.Rename rename)
            {
                if (entries[from].Caption==rename.Text) return false;
                entries[from] = entries[from] with { Caption=rename.Text };
            }
            else
            {
                int to = change is Change.Move move ? Find(move.Onto) : -1;
                if (change is Change.Move && (to<0 || to==from) ||
                    change is Change.Remove && entries.Count<=2) return false;
                // Mirror ScriptEditor.EditChoiceOrder. Carry the target input
                // with its option, and only then rebuild the one-based timeout.
                var moving = entries[from];
                var timeout = entries.ElementAtOrDefault((timer?.DefaultOption ?? 1)-1);
                entries.RemoveAt(from);
                int fallback = Math.Min(from,entries.Count-1);
                if (to>=0) entries.Insert(to,moving);
                else selected = entries[fallback].Key;
                if (Choice.Kind==ScriptNodeKind.TimedChoice)
                {
                    int next = timeout==null ? -1 : Find(timeout.Key);
                    timer = (timer ?? new()) with { DefaultOption=1+(next<0 ? fallback : next) };
                }
            }
            history.Push(before);
            Restore(new(entries.ToArray(),timer,selected));
        }
        Revision++;
        Changed?.Invoke();
        return true;
    }

    private void Restore(Snapshot snapshot)
    {
        Choice.Options.Clear();
        Choice.TargetInputs = null;
        foreach (var row in snapshot.Entries)
        {
            row.Option.Text = row.Caption;
            if (row.Input!=0) (Choice.TargetInputs ??= new()).Add(Choice.Options.Count,row.Input);
            Choice.Options.Add(row.Option);
        }
        Choice.ChoiceSettings = snapshot.Timer;
        Selection = snapshot.Selection;
    }
}
