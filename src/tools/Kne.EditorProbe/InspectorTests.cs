// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.CompilerServices;
using System.Text.Json;
using static Kne.EditorProbe.Fixtures;
using Lidara.UI.Core;
using Xunit;

namespace Kne.EditorProbe;

public sealed class InspectorTests
{
    [Theory]
    [InlineData(640)]
    [InlineData(1280)]
    public void RecordedEditsHaveIdenticalResults(int size)
    {
        var tape = File.ReadLines(Path.Combine(AppContext.BaseDirectory,"references",size.ToString(),"events.jsonl"))
            .Select(s=>JsonSerializer.Deserialize<JsonElement>(s)).Where(e=>e.GetProperty("generation").GetString()=="choices")
            .ToDictionary(e=>e.GetProperty("action").GetString()!);
        var mvvm = Play(true);
        var mvu = Play(false);
        Assert.Equal(4,mvvm.Count);
        for (int i=0;i<mvvm.Count;i++) Assert.True(mvvm[i].AsSpan().SequenceEqual(mvu[i]));

        List<byte[]> Play(bool mvvm)
        {
            using var p = new Probe(size);
            using var view = new Inspector(p.Root,mvvm);
            var doc = Create();
            view.Open(doc);
            var result = new List<byte[]>();
            void Verify(string action,int selected)
            {
                var state = tape[action].GetProperty("state");
                var options = state.GetProperty("options").EnumerateArray().ToArray();
                var rows = doc.Read();
                Assert.Equal(options.Length,rows.Length);
                Assert.Equal(result.Count+1,doc.Revision);
                Assert.Equal(doc.Revision+1,view.Publications);
                Assert.Equal(selected,doc.Selection);
                Assert.Equal(p.Node("edit-"+selected).Id,p.Input.Focused);
                Assert.Equal(state.GetProperty("port").GetString(),p.Node("port-"+selected).Semantics.Name);
                for (int i=0;i<rows.Length;i++)
                {
                    var r = rows[i];
                    Assert.Equal(options[i].GetProperty("Text").GetString(),r.Text);
                    Assert.Equal(options[i].GetProperty("Target").GetString(),r.Target);
                    var field = p.Node("edit-"+r.Key);
                    Assert.Equal("edit",field.Semantics.Role);
                    Assert.Equal("Вариант "+(i+1),field.Semantics.Name);
                    Assert.Equal(r.Text,field.Semantics.Value);
                    Assert.Equal(r.Text,p.Node("port-"+r.Key).Semantics.Name);
                    Assert.Equal(field.Bounds,field.Visible);
                    Assert.Equal(rows.Length==2,p.Node("remove-"+r.Key).Semantics.Disabled);
                    p.Center("port-"+r.Key);
                }
                Assert.False(p.Root.TryPresent());
                result.Add(p.Capture($"{size}-{(mvvm?"mvvm":"mvu")}-{action}"));
            }

            var field = p.Node("edit-3");
            Assert.True(p.Input.Focus(field.Id));
            Assert.True(p.Input.Text("К морю"));
            Verify("rename",3);
            var editor = view.Editor(3);
            Assert.True(p.Input.Key(UiKey.Left,shift:true));
            var selection = (editor.Anchor,editor.Caret);
            Assert.NotEqual(selection.Anchor,selection.Caret);
            var from = p.Center("port-3");
            var to = p.Center("port-1");
            Assert.True(p.Input.Press(from.X,from.Y));
            p.Input.Drag(to.X,to.Y);
            view.Drop(to.X,to.Y);
            Verify("move",3);
            Assert.Same(editor,view.Editor(3));
            Assert.Equal(selection,(editor.Anchor,editor.Caret));
            Assert.Equal(field.Id,p.Input.Focused);
            Assert.Equal(1,doc.Choice.ChoiceSettings!.DefaultOption);
            var remove = p.Center("port-3");
            view.RightClick(remove.X,remove.Y);
            Verify("remove",1);
            Assert.False(p.Input.SetValue(field.Id,"Поздний ввод"));
            Assert.False(p.Input.Invoke(p.Node("remove-1").Id));
            view.Key(UiKey.Undo);
            Verify("undo",3);
            Assert.NotEqual(field.Id,p.Input.Focused);
            Assert.Equal("dialogue",doc.Choice.Options[0].Target);
            var graph = new GraphViewport(Source(1000));
            view.Replace(graph.Describe(p.View.LogicalSize,new(0,0,1)));
            Assert.Equal(0,doc.Listeners);
            Assert.False(p.Input.SetValue(field.Id,"Старый документ"));
            Assert.Contains(p.Frame.Nodes,n=>n.Key=="block-start");
            Assert.DoesNotContain(p.Frame.Nodes,n=>n.Key.StartsWith("edit-"));
            return result;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void KeyboardPreservesDuplicateAnswersAndPorts(bool mvvm)
    {
        using var p = new Probe(640);
        using var view = new Inspector(p.Root,mvvm);
        var doc = Create(false);
        doc.Choice.TargetInputs = new() { [2]=2 };
        view.Open(doc);
        Assert.True(p.Input.Key(UiKey.Tab));
        Assert.Equal(p.Node("remove-1").Id,p.Input.Focused);
        Assert.True(p.Input.Key(UiKey.Tab,shift:true));
        Assert.Equal(p.Node("edit-1").Id,p.Input.Focused);
        long field = p.Node("edit-3").Id;
        Assert.True(p.Input.SetValue(field,"Да"));
        Assert.True(p.Input.SetValue(field,"Да"));
        view.Key(UiKey.Up,ctrl:true);
        view.Key(UiKey.Up,ctrl:true);
        view.Key(UiKey.Up,ctrl:true);
        Assert.Equal(3,doc.Revision);
        Assert.Equal(field,p.Input.Focused);
        Assert.Equal(2,doc.Choice.TargetInput(0));
        Assert.Equal(0,doc.Choice.TargetInput(2));
        Assert.Null(doc.Choice.ChoiceSettings);
        Assert.True(p.Input.Key(UiKey.Tab));
        Assert.True(p.Input.Key(UiKey.Enter));
        Assert.Null(doc.Choice.TargetInputs);
        view.Key(UiKey.Undo);
        Assert.Equal(2,doc.Choice.TargetInput(0));
        Assert.Equal(5,doc.Revision);
    }

    [Fact]
    public void ModelNotificationUpdatesOnlyTheBoundDocument()
    {
        using var p = new Probe(640);
        using var view = new Inspector(p.Root,true);
        var doc = Create();
        view.Open(doc);
        Assert.True(p.Input.Compose("未"));
        Assert.Equal(0,doc.Revision);
        view.Open(doc);
        Assert.False(p.Input.Composing);
        Assert.Equal(1,doc.Listeners);
        Assert.True(doc.Apply(new Change.Rename(2,"К далёкому северному побережью")));
        Assert.Equal("К далёкому северному побережью",view.Node("edit-2").Semantics.Value);
        Assert.Equal(view.Node("edit-2").Semantics.Value,view.Node("port-2").Semantics.Name);
        Assert.Equal(1,doc.Revision);
        var removed = p.Input.Focused;
        view.Dispose();
        Assert.Equal(0,doc.Listeners);
        Assert.Null(p.Root.LastPresented);
        Assert.False(p.Input.SetValue(removed,"Невидимый ввод"));
    }

    [Fact]
    public void DisconnectAtMinimumPreservesRowsAndUndoRestoresTheDestinationInput()
    {
        using var p = new Probe(640);
        using var view = new Inspector(p.Root, true);
        var doc = Create();
        doc.Choice.TargetInputs = new() { [2] = 2 };
        Assert.True(doc.Apply(new Change.Remove(2)));
        view.Open(doc);
        var port = p.Center("port-3");
        view.RightClick(port.X, port.Y);
        Assert.Equal(new[] { 1, 3 }, doc.Read().Select(answer => answer.Key));
        Assert.Null(doc.Choice.Options[1].Target);
        Assert.Equal(0, doc.Choice.TargetInput(1));
        Assert.False(doc.Apply(new Change.Disconnect(3)));
        Assert.False(doc.Apply(new Change.Remove(3)));
        view.Key(UiKey.Undo);
        Assert.Equal("dialogue", doc.Choice.Options[1].Target);
        Assert.Equal(2, doc.Choice.TargetInput(1));
        Assert.Equal(2, doc.Choice.ChoiceSettings!.DefaultOption);
    }

    [Fact]
    public void RejectedDropsDoNotWriteHistory()
    {
        using var p = new Probe(640);
        using var view = new Inspector(p.Root,true);
        var doc = Create();
        view.Open(doc);
        var point = p.Center("port-3");
        Assert.True(p.Input.Press(point.X,point.Y));
        view.Drop(-1,-1);
        Assert.True(p.Input.Press(point.X,point.Y));
        view.Drop(point.X,point.Y);
        Assert.Equal(0,p.Input.Captured);
        Assert.Equal(0,doc.Revision);
        Assert.False(doc.Apply(new Change.Undo()));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Model,WeakReference Editor) Replace(Inspector view, Probe p)
    {
        var old = Create();
        view.Open(old);
        Assert.Equal(1,old.Listeners);
        var editor = new WeakReference(view.Editor(1));
        var lifetime = p.Root.DocumentLifetime;
        Assert.True(p.Input.Compose("未"));
        var field = p.Input.Focused;
        var pos = p.Center("port-3");
        Assert.True(p.Input.Press(pos.X,pos.Y));
        view.Open(Create());
        Assert.True(lifetime.IsCancellationRequested);
        Assert.Equal(0,old.Listeners);
        Assert.False(p.Input.Composing);
        Assert.Equal(0,p.Input.Captured);
        Assert.False(p.Input.SetValue(field,"Старое значение"));
        int renders = view.Publications;
        Assert.True(old.Apply(new Change.Rename(1,"Старая модель")));
        Assert.Equal(renders,view.Publications);
        Assert.Equal("Да",p.Node("edit-1").Semantics.Value);
        return (new(old),editor);
    }

    [Fact]
    public void DetachReleasesModelAndCancelsPendingInput()
    {
        using var p = new Probe(640);
        using var view = new Inspector(p.Root,true);
        var discarded = Enumerable.Range(0,90).Select(_=>Replace(view,p)).ToArray();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.All(discarded,old=>
        {
            Assert.False(old.Model.IsAlive);
            Assert.False(old.Editor.IsAlive);
        });
        GC.KeepAlive(view);
    }
}
