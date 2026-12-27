// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

// Pan is in client DIP. Events and UiFrame bounds use physical client pixels.
// A host offsets screen coordinates by the client origin before calling this.
internal readonly record struct CanvasView(UiViewport Viewport, UiTransform Camera)
{
    internal UiTransform Pixels
    {
        get
        {
            var p=Viewport.Projection;
            return new(p.X+p.Scale*Camera.X,p.Y+p.Scale*Camera.Y,p.Scale*Camera.Scale);
        }
    }

    internal UiRect World
    {
        get
        {
            var (x,y)=Camera.ToLocal(0,0);
            var size=Viewport.LogicalSize;
            return new(x,y,size.Width/Camera.Scale,size.Height/Camera.Scale);
        }
    }
}

internal enum PartKind { Wire, Card, Title, Summary, Input, Output, InputLabel, OutputLabel }
internal readonly record struct CanvasPart(PartKind Kind,int Index,int Row);

internal sealed class FlowCanvas : IFrameReceiver, IDisposable
{
    private sealed class Piece : UiComponent<UiVisual>
    {
        protected override UiVisual Describe() => Parameters;
    }

    private readonly List<int> cards=[], links=[];
    private readonly List<UiElement> elements=[];
    private readonly Dictionary<string,CanvasPart> parts=new(StringComparer.Ordinal);
    internal CanvasIndex Index { get; private set; }
    internal CanvasMotion? Motion { get; set; }
    internal CanvasBlock Block(int i) => Motion?.Block(i) ?? Index.Blocks[i];
    internal Wire Link(int i) => Motion?.Link(i) ?? Index.Wires[i];
    private readonly HashSet<string> selection=new(StringComparer.Ordinal);
    internal IReadOnlySet<string> Selection => selection;

    internal void SetSelection(IEnumerable<string> ids)
    {
        var copy=ids.ToArray();
        selection.Clear();
        selection.UnionWith(copy);
        Selected=copy.FirstOrDefault();
    }

    internal void Replace(CanvasIndex index)
    {
        Root.Input.CancelPress();
        Motion=null;
        Index=index;
        SetSelection(selection.Intersect(index.Blocks.Select(b=>b.Id)));
    }
    internal UiRoot Root { get; }
    internal UiFrame Frame { get; private set; }
    internal CanvasView View { get; private set; }
    internal CanvasPart Part(UiNode node) => parts[node.Key];
    internal string? Selected { get; private set; }
    internal IReadOnlyList<int> VisibleLinks => links;
    internal int VisibleCards { get; private set; }

    internal FlowCanvas(CanvasIndex index)
    {
        Index=index;
        Root=new(this);
        Root.Input.Invoked+=Select;
    }

    void IFrameReceiver.Receive(UiFrame frame) => Frame=frame;
    private void Select(long id)
    {
        foreach (var node in Frame.Nodes)
            if (node.Id==id && node.Semantics.Role=="button")
            {
                SetSelection([node.Semantics.Value!]);
                break;
            }
    }

    internal void Update(CanvasView view)
    {
        var camera=view.Camera;
        if (!double.IsFinite(camera.X) || !double.IsFinite(camera.Y) ||
            !double.IsFinite(camera.Scale) || camera.Scale is < .4 or > 1.5)
            throw new ArgumentOutOfRangeException(nameof(view));
        if (view.Viewport!=View.Viewport) Root.SetViewport(view.Viewport);
        View=view;
        var world=view.World;
        Index.Query(world,cards,links);
        Motion?.Include(world,cards,links);
        elements.Clear(); parts.Clear(); VisibleCards=0;

        // The image keys are host-defined vector primitives. Lidara owns
        // clipping, identity, focus and paint order for every visible part.
        void Add(PartKind kind,int index,int row,UiRect rect,string? name=null)
        {
            if (rect.Intersect(world).IsEmpty) return;
            bool card=kind==PartKind.Card;
            bool port=kind is PartKind.Input or PartKind.Output;
            var id=kind==PartKind.Wire ? index.ToString() : Index.Blocks[index].Id;
            string key=$"{kind}/{row}/{id}";
            parts.Add(key,new(kind,index,row));
            var box=camera.Map(rect);
            var semantics=card ? new UiSemantics("button",name,id,Selected:selection.Contains(id),Action:"invoke") :
                port ? new UiSemantics("port",name) : default;
            var visual=new UiVisual(new(Width:rect.Width,Height:rect.Height),new(box.X,box.Y,camera.Scale),
                semantics,HitTest:card || port,Image:key);
            elements.Add(UiElement.Create<Piece,UiVisual>(key,visual));
            if (card) VisibleCards++;
        }

        foreach (int i in links) Add(PartKind.Wire,i,0,Link(i).Bounds);
        foreach (int i in cards)
        {
            var b=Block(i);
            var r=b.Box;
            Add(PartKind.Card,i,0,r,b.Title+" · "+b.Summary);
            Add(PartKind.Title,i,0,new(r.X+10,r.Y+1.5,r.Width-20,32));
            Add(PartKind.Summary,i,0,new(r.X+15,r.Y+38.5,r.Width-30,40));
            for (int j=0;j<b.Inputs.Length;j++)
            {
                double y=b.Anchor(j,false);
                Add(PartKind.Input,i,j,new(r.X-11,y-11,22,22),b.Inputs[j]);
                if (b.Inputs[j]!="Вход")
                    Add(PartKind.InputLabel,i,j,new(r.X+14,y-10,r.Width/2-16,20));
            }
            for (int j=0;j<b.Outputs.Length;j++)
            {
                double y=b.Anchor(j,true);
                Add(PartKind.Output,i,j,new(r.X+r.Width-11,y-11,22,22),b.Outputs[j].Label);
                double left=b.Inputs.Length>1 || b.Inputs.Length==1 && b.Inputs[0]!="Вход" ? r.Width/2 : 20;
                Add(PartKind.OutputLabel,i,j,new(r.X+left,y-10,r.Width-left-14,20));
            }
        }
        Root.SetContent(UiElement.Create<Piece,UiVisual>("canvas",new(Semantics:new("group","Блок-схема")),elements.ToArray()));
        Root.TryPresent();
    }

    public void Dispose()
    {
        Root.Input.Invoked-=Select;
        Root.Dispose();
    }
}
