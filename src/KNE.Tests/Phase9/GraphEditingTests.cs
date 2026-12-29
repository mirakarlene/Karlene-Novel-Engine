// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Editing;
using Xunit;

namespace KNE.Tests.Phase9;

public sealed class GraphEditingTests
{
    [Fact]
    public void InputPorts_KeepCancelInputWhenAddingErrorAndDetachOnlyRemovedWires()
    {
        var input=new TextInputSettings { BranchOnResult=true, HasCancelOutput=true };
        var n=new GraphNode { Kind=ScriptNodeKind.TextInput, Input=input };
        n.SetOutput(0,"ok",1);
        n.SetOutput(1,"same",3);
        PropertyPorts.SetInput(n,input with { HasErrorOutput=true });
        Assert.Equal(3,n.TargetInput(2));
        Assert.Null(n.True);
        n.SetOutput(1,"same",2);
        PropertyPorts.SetInput(n,input);
        Assert.Equal(3,n.TargetInput(1));
        Assert.Equal("same",n.False);
        Assert.Null(n.True);
        Assert.Equal(0,n.TargetInput(2));
        Assert.Throws<ArgumentException>(()=>PropertyPorts.SetInput(n,input with { MaximumLength=0 }));
        Assert.Equal("same",n.False);
        PropertyPorts.SetInput(n,new());
        Assert.Null(n.False);
        Assert.Equal("ok",n.Next);
        Assert.Equal(1,n.TargetInput(0));
    }

    [Fact]
    public void Switch_ChangingCaseCountMovesDefaultAndContinuationTogetherWithTheirInputs()
    {
        var n=new GraphNode { Kind=ScriptNodeKind.Switch,Options=[new(){ Text="one" }] };
        n.SetOutput(0,"a",1);
        n.SetOutput(1,"b",2);
        n.SetOutput(2,"c",3);
        PropertyPorts.SetBranches(n,["first","second"]);
        Assert.Equal(["a",null,"b","c"],n.Outputs().Select(p=>p.Target));
        Assert.Equal([1,0,2,3],Enumerable.Range(0,4).Select(n.TargetInput));
        PropertyPorts.SetBranches(n,["first"]);
        Assert.Equal(["a","b","c"],n.Outputs().Select(p=>p.Target));
        Assert.Throws<ArgumentException>(()=>PropertyPorts.SetBranches(n,[]));
        Assert.Equal([1,2,3],Enumerable.Range(0,3).Select(n.TargetInput));
    }

    private static GraphDocument Scene(bool timed = true) => new()
    {
        Nodes = [
            new() { Id = "start", Kind = ScriptNodeKind.Start, Next = "choice" },
            new() { Id = "choice", Kind = timed ? ScriptNodeKind.TimedChoice : ScriptNodeKind.Choice,
                ChoiceSettings = timed ? new() { DefaultOption = 3 } : null,
                TargetInputs = new() { [2] = 2 },
                Options = [new() { Text = "Да" }, new() { Text = "Да" },
                    new() { Target = "end", Lock = new() { Effect = "strike" } }] },
            new() { Id = "end", Kind = ScriptNodeKind.End, X = 100, Y = -50 }
        ]
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChoiceChangesCarryIdentityInputAndTimerAndSurviveUndo(bool timed)
    {
        var graph = Scene(timed);
        string before = graph.Serialize();
        var history = new GraphHistory<string>(s => s.Length * 2L);
        void Remember() => history.Remember(graph.Serialize());
        var node = graph.Nodes[1];
        var answer = node.Options[2];
        Assert.False(ChoiceEdits.Rename(answer, "", Remember));
        Assert.False(ChoiceEdits.Reorder(node, node.Options, 2, 2, Remember).Changed);
        Assert.False(ChoiceEdits.Reorder(node, node.Options, -1, 0, Remember).Changed);
        Assert.Empty(history.UndoSnapshots);
        Assert.True(ChoiceEdits.Rename(answer, "Да", Remember));
        Assert.True(ChoiceEdits.Reorder(node, node.Options, 2, 0, Remember).Changed);
        Assert.Same(answer, node.Options[0]);
        Assert.Equal("strike", answer.Lock!.Effect);
        Assert.Equal(2, node.TargetInput(0));
        Assert.Equal(0, node.TargetInput(2));
        if (timed) Assert.Equal(1, node.ChoiceSettings!.DefaultOption);
        else Assert.Null(node.ChoiceSettings);
        Assert.True(ChoiceEdits.Disconnect(node, node.Options, 0, Remember).Removed);
        Assert.Equal(2, node.Options.Count);
        Assert.Null(node.TargetInputs);
        Assert.False(ChoiceEdits.Reorder(node, node.Options, 0, null, Remember).Changed);
        string after = graph.Serialize();
        void Restore(string json) => graph = GraphDocument.Parse(json);
        for (int i = 0; i < 3; i++) Assert.True(history.Undo(graph.Serialize, Restore));
        Assert.Equal(before, graph.Serialize());
        for (int i = 0; i < 3; i++) Assert.True(history.Redo(graph.Serialize, Restore));
        Assert.Equal(after, graph.Serialize());
    }

    [Fact]
    public void RemovingLastDefaultFallsBackToLastRemainingAnswer()
    {
        var node = Scene().Nodes[1];
        int edits = 0;
        var change = ChoiceEdits.Reorder(node, node.Options, 2, null, () => edits++);
        Assert.Equal(3, change.OldDefault);
        Assert.Equal(2, change.NewDefault);
        Assert.Equal(2, node.ChoiceSettings!.DefaultOption);
        Assert.True(ChoiceEdits.Add(node.Options, () => edits++));
        Assert.Empty(node.Options[^1].Text);
        Assert.Equal(2, edits);
    }

    [Fact]
    public void HistoryKeepsNewestWithinBothLimitsAndTransfersOnlyAfterSuccessfulRestore()
    {
        var history = new GraphHistory<long>(length => length);
        for (int i = 0; i <= 100; ++i) history.Remember(i);
        Assert.Equal(100, history.UndoSnapshots.Count);
        Assert.Equal(1, history.UndoSnapshots.Last());
        const int half = 8 * 1024 * 1024;
        history.Remember(half);
        history.Remember(half);
        Assert.Equal(2, history.UndoSnapshots.Count);
        Assert.Throws<FormatException>(() => history.Undo(() => 1, _ => throw new FormatException()));
        Assert.Empty(history.RedoSnapshots);
        Assert.Equal(2, history.UndoSnapshots.Count);
        Assert.True(history.Undo(() => 2 * half + 1, _ => { }));
        Assert.True(history.Undo(() => 42, _ => { }));
        Assert.Equal(42, Assert.Single(history.RedoSnapshots));
        history.Remember(2 * half + 1);
        Assert.Equal(2 * half + 1, Assert.Single(history.UndoSnapshots));
        Assert.Empty(history.RedoSnapshots);
    }

    [Fact]
    public void PasteIsAtomicAndOnlyInternalLinksSurviveCopyAndDelete()
    {
        var edits = GraphEdits.Portable;
        var graph = Scene();
        var all = graph.Nodes.Select(n => n.Id).ToHashSet();
        string json = edits.Copy(graph, all, out int count)!;
        Assert.Equal(2, count);
        string original = graph.Serialize();
        var history = new GraphHistory<string>(s => s.Length * 2L);
        PasteResult<GraphDocument>? Paste(string text, int limit) =>
            edits.Paste(graph, text, limit, null, _ => 100, history.Remember);
        Assert.Throws<InvalidOperationException>(() => Paste(json, 4));
        Assert.Throws<System.IO.InvalidDataException>(() => Paste("{", 5));
        Assert.Equal(original, graph.Serialize());
        Assert.Empty(history.UndoSnapshots);
        var result = Paste(json, 5)!;
        Assert.Equal(original, Assert.Single(history.UndoSnapshots));
        Assert.Equal(5, result.Graph.Nodes.Count);
        Assert.DoesNotContain(result.Selection, all.Contains);
        var copy = result.Graph.Nodes[3];
        Assert.Equal(32, copy.X);
        Assert.Equal(result.Selection[1], copy.Options[2].Target);
        Assert.Equal(2, copy.TargetInput(2));
        Assert.True(edits.Delete(result.Graph, new HashSet<string> { result.Selection[1] }, () => { }));
        Assert.Null(copy.Options[2].Target);
        Assert.Null(copy.TargetInputs);
        Assert.Equal("end", result.Graph.Nodes[1].Options[2].Target);
        var fragment = edits.Copy(graph, new HashSet<string> { "choice" }, out _);
        var single = Assert.Single(GraphDocument.Parse(fragment!).Nodes);
        Assert.Null(single.Options[2].Target);
        Assert.Null(single.TargetInputs);
    }

    [Fact]
    public void PointerSamplesUseOriginalCoordinatesAndInsertionHonorsCapacity()
    {
        var graph = Scene();
        var edits = GraphEdits.Portable;
        int editsMade = 0;
        void Record() => editsMade++;
        var node = new GraphNode { Kind = ScriptNodeKind.Dialogue };
        Assert.Throws<InvalidOperationException>(() => edits.Insert(graph, node, new(), 3, Record));
        Assert.Throws<InvalidOperationException>(() =>
            edits.Insert(graph, new() { Kind = ScriptNodeKind.Start }, new(), 4, Record));
        edits.Insert(graph, node, new(105, 65), 4, Record);
        Assert.Equal(1, editsMade);
        var initial = GraphEdits.Positions(graph, new HashSet<string> { node.Id, "end" });
        GraphEdits.Move(graph, initial, new(2e9, -2e9));
        Assert.Equal(1e9, node.X);
        GraphEdits.Move(graph, initial, new(-10, 20));
        Assert.Equal((-10d, 20d), (node.X, node.Y));
        Assert.Equal((90d, -30d), (graph.Nodes[2].X, graph.Nodes[2].Y));
        Assert.Throws<ArgumentOutOfRangeException>(() => GraphEdits.Move(graph, initial, new(double.NaN, 0)));
        GraphEdits.Resize(node, new(1, 2), 10, 5000);
        Assert.Equal(160, node.Width);
        Assert.Equal(4096, node.Height);
        Assert.Throws<ArgumentOutOfRangeException>(() => GraphEdits.Resize(node, new(0, double.NaN), 200, 200));
        Assert.Equal((1d, 2d), (node.X, node.Y));
        Assert.Equal(0, graph.Nodes[0].X);
    }
}
