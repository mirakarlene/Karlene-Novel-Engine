// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using Lidara.UI.Controls;
using Lidara.UI.Core;

namespace Kne.EditorProbe;

internal sealed record InspectorState(string Category, Answer[] Rows, string[] Ports, int Selected)
{
    internal static InspectorState Read(ChoiceDocument model) =>
        new(model.Choice.Kind==ScriptNodeKind.TimedChoice ? "Выбор с таймером" : "Выбор",
            model.Read(),model.Choice.Outputs().Select(p=>p.Label).ToArray(),model.Selection);
}

// The two presenters differ only in how they update the same controls.
// A notification is never translated back into a second document command.
internal abstract class Binding(InspectorState initial) : IDisposable
{
    internal InspectorState State { get; private set; } = initial;
    internal event Action? Invalidated;
    internal bool Active { get; private set; } = true;
    internal abstract void Dispatch(Change change);
    protected void Publish(InspectorState next)
    {
        if (!Active) return;
        State = next;
        Invalidated?.Invoke();
    }
    public virtual void Dispose()
    {
        Active = false;
        Invalidated = null;
    }
}

internal sealed class ChoiceViewModel : Binding
{
    private readonly ChoiceDocument model;
    internal ChoiceViewModel(ChoiceDocument model) : base(InspectorState.Read(model))
    {
        this.model = model;
        model.Changed += Refresh;
    }

    private void Refresh() => Publish(InspectorState.Read(model));
    internal override void Dispatch(Change change)
    {
        if (Active) model.Apply(change);
    }
    public override void Dispose()
    {
        model.Changed -= Refresh;
        base.Dispose();
    }
}

internal sealed class ChoiceUpdate(ChoiceDocument model) : Binding(InspectorState.Read(model))
{
    internal override void Dispatch(Change change)
    {
        if (Active && model.Apply(change)) Publish(InspectorState.Read(model));
    }
}

internal sealed class Inspector(UiRoot root, bool mvvm) : IDisposable
{
    private readonly UiControls ui = new(UiTheme.Dark);
    private readonly Dictionary<int,UiEditor> fields = [];
    private Binding? binding;
    internal int Publications { get; private set; }
    internal UiEditor Editor(int key) => fields[key];
    internal UiNode Node(string key) => root.LastPresented!.Value.Nodes.Single(n=>n.Key==key);

    internal void Open(ChoiceDocument document)
    {
        Disconnect();
        binding = mvvm ? new ChoiceViewModel(document) : new ChoiceUpdate(document);
        binding.Invalidated += Render;
        Render(replace:true);
    }

    internal void Replace(UiElement graph)
    {
        Disconnect();
        root.ReplaceDocument(graph);
        root.TryPresent();
    }

    public void Dispose()
    {
        if (binding==null) return;
        // A root can outlive its inspector. Detach the retained callbacks
        // as well as unsubscribing from the model, including on final close.
        Disconnect();
        root.ReplaceDocument(null);
    }

    private void Disconnect()
    {
        if (binding!=null) binding.Invalidated -= Render;
        binding?.Dispose();
        binding = null;
        fields.Clear();
    }

    private void Render() => Render(false);

    private void Render(bool replace)
    {
        var owner = binding!;
        var state = owner.State;
        var ports = new List<UiElement> { ui.Label("category",state.Category,20) };
        var inspector = new List<UiElement> { ui.Label("header","Варианты ответа",20) };
        foreach (int missing in fields.Keys.Except(state.Rows.Select(row=>row.Key)).ToArray())
            fields.Remove(missing);
        for (int i=0;i<state.Rows.Length;i++)
        {
            var row = state.Rows[i];
            int key = row.Key;
            // Keep selection and composition on reorder. Only an external
            // value change (including undo) needs a fresh editing buffer.
            if (!fields.TryGetValue(key,out var edit) || edit.Value!=row.Text)
                fields[key] = edit = new(row.Text,singleLine:true);
            string name = "Вариант "+(i+1);
            ports.Add(ui.Button("port-"+key,state.Ports[i],()=>root.Input.Focus(Node("edit-"+key).Id),
                primary:state.Selected==key));
            inspector.Add(ui.Panel("row-"+key,new(UiFlow.Column,Gap:6,Padding:8),ui.Theme.Panel,
                ui.Label("caption-"+key,name),
                ui.Field("edit-"+key,name,edit,()=>owner.Dispatch(new Change.Rename(key,edit.Value))),
                ui.Button("remove-"+key,"Удалить вариант "+(i+1),
                    ()=>owner.Dispatch(new Change.Remove(key)),state.Rows.Length>2)));
        }
        var layout = new UiLayout(UiFlow.Column,Width:420,Gap:10,Padding:16);
        var content = ui.Panel("inspector",new(UiFlow.Row,Gap:20,Padding:16),ui.Theme.Canvas,
            ui.Panel("ports",layout,ui.Theme.Panel,ports.ToArray()),
            ui.Panel("properties",layout,null,inspector.ToArray()));
        if (replace) root.ReplaceDocument(content);
        else root.SetContent(content);
        root.TryPresent();
        root.Input.Focus(Node("edit-"+state.Selected).Id);
        root.TryPresent();
        Publications++;
    }

    // Drag targets are resolved from the accepted frame. A stale release,
    // a drop outside the port group or a changed document cannot edit a row.
    internal void Drop(double x,double y)
    {
        var frame = root.LastPresented;
        long source = root.Input.Captured;
        root.Input.CancelPress();
        if (frame is not { } current || source==0 || current.Hit(x,y) is not { } hit) return;
        var origin = current.Nodes.FirstOrDefault(n=>n.Id==source);
        if (Port(origin.Key,out int from) && Port(hit.Key,out int onto))
            binding?.Dispatch(new Change.Move(from,onto));

        static bool Port(string? name,out int key)
        {
            key = 0;
            return name?.StartsWith("port-",StringComparison.Ordinal)==true && int.TryParse(name.AsSpan(5),out key);
        }
    }

    internal void RightClick(double x,double y)
    {
        if (binding==null || root.LastPresented?.Hit(x,y) is not { } hit) return;
        var rows = binding.State.Rows;
        if (rows.Length<=2) return;
        var target = rows.FirstOrDefault(r=>"port-"+r.Key==hit.Key);
        if (target!=null) binding.Dispatch(new Change.Remove(target.Key));
    }

    internal void Key(UiKey key,bool ctrl=false)
    {
        if (binding==null) return;
        // The editor host routes Ctrl+Z to document history before the
        // text field's private undo. Ctrl+arrows are the pointer alternative.
        if (key==UiKey.Undo) binding.Dispatch(new Change.Undo());
        else if (ctrl && key is UiKey.Up or UiKey.Down)
        {
            var rows = binding.State.Rows;
            int index = Array.FindIndex(rows,r=>Node("edit-"+r.Key).Id==root.Input.Focused);
            int next = index+(key==UiKey.Up ? -1 : 1);
            if (index>=0 && (uint)next<rows.Length) binding.Dispatch(new Change.Move(rows[index].Key,rows[next].Key));
        }
        else root.Input.Key(key);
    }
}
