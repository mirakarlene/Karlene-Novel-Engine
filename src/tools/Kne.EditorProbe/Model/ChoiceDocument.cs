// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using KNE.Editing;

namespace Kne.EditorProbe;

// Keys live only in this editing session. Saving still uses the original
// .knegraph array and zero-based port indices. Duplicate captions are valid.
internal sealed record Answer(int Key, string Text, string? Target, int Input);
internal abstract record Change
{
    internal sealed record Rename(int Key, string Text) : Change;
    internal sealed record Move(int Key, int Onto) : Change;
    internal sealed record Remove(int Key) : Change;
    internal sealed record Disconnect(int Key) : Change;
    internal sealed record Undo : Change;
}

internal sealed class ChoiceDocument
{
    // Keys and selection are transient. Only the graph uses the project codec.
    private sealed record Snapshot(string Json, int[] Keys, int Selection);
    private readonly GraphHistory<Snapshot> history = new(s => s.Json.Length * 2L);
    private readonly Dictionary<GraphOption, int> keys = new();
    internal GraphDocument Graph { get; private set; }
    internal GraphNode Choice { get; private set; }
    internal int Selection { get; private set; }
    internal int Revision { get; private set; }
    internal event Action? Changed;
    internal int Listeners => Changed?.GetInvocationList().Length ?? 0;

    internal ChoiceDocument(GraphDocument graph)
    {
        Graph = graph;
        Choice = graph.Nodes.Single(n => n.Kind is ScriptNodeKind.Choice or ScriptNodeKind.TimedChoice);
        foreach (var option in Choice.Options) keys.Add(option, keys.Count + 1);
        Selection = keys[Choice.Options[0]];
    }

    internal Answer[] Read() => Choice.Options.Select((o,i) =>
        new Answer(keys[o],o.Text,o.Target,Choice.TargetInput(i))).ToArray();

    private Snapshot Capture(int selected) => new(Graph.Serialize(), Choice.Options.Select(o => keys[o]).ToArray(), selected);

    private void Restore(Snapshot snapshot)
    {
        var restored = GraphDocument.Parse(snapshot.Json);
        Choice = restored.Nodes.Single(n => n.Id == Choice.Id);
        Graph = restored;
        keys.Clear();
        for (int i = 0; i < snapshot.Keys.Length; ++i) keys.Add(Choice.Options[i], snapshot.Keys[i]);
        Selection = snapshot.Selection;
    }

    internal bool Apply(Change change)
    {
        if (change is Change.Undo)
        {
            if (!history.Undo(() => Capture(Selection), Restore)) return false;
        }
        else
        {
            int key = change switch
            {
                Change.Move m => m.Key, Change.Rename r => r.Key, Change.Remove d => d.Key,
                Change.Disconnect d => d.Key, _ => throw new ArgumentOutOfRangeException(nameof(change))
            };
            var answers = Choice.Options;
            int Find(int id) => answers.FindIndex(o => keys[o] == id);
            int from = Find(key);
            if (from < 0) return false;
            var option = answers[from];
            void Remember() => history.Remember(Capture(key));
            var edit = change switch
            {
                Change.Rename rename => new ChoiceEdit(ChoiceEdits.Rename(option, rename.Text, Remember)),
                Change.Move move => ChoiceEdits.Reorder(Choice, answers, from, Find(move.Onto), Remember),
                Change.Disconnect => ChoiceEdits.Disconnect(Choice, answers, from, Remember),
                Change.Remove => ChoiceEdits.Reorder(Choice, answers, from, null, Remember),
                _ => throw new ArgumentOutOfRangeException(nameof(change))
            };
            if (!edit.Changed) return false;
            if (edit.Removed) keys.Remove(option);
            Selection = edit.Removed ? keys[answers[Math.Min(from, answers.Count - 1)]] : key;
        }
        Revision++;
        Changed?.Invoke();
        return true;
    }
}
