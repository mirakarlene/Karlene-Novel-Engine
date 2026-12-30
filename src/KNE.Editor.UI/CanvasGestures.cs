// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal readonly record struct CanvasPort(string Id,int? Output);
internal interface ICanvasActions
{
    void Select(string[] ids);
    void Move(double dx,double dy);
    void Resize(string id,UiRect bounds);
    void Connect(CanvasPort a,CanvasPort b);
    void Disconnect(CanvasPort port);
    void Camera(UiTransform camera);
}

internal sealed class CanvasGestures(FlowCanvas canvas,ICanvasActions actions)
{
    private enum Mode { Idle, Move, Resize, Area, Link, Disconnect, Pan, Map }
    private Mode mode;
    private double startX,startY,dx,dy,mapX,mapY;
    private CanvasIndex? source;
    private CanvasView origin;
    private int index,horizontal,vertical;
    private string[] before=[];
    private bool additive;
    private CanvasPort port;
    private CanvasPort? pending;
    internal bool Captured => mode!=Mode.Idle;
    internal bool MovingCamera => mode is Mode.Pan or Mode.Map;
    internal bool Right => mode is Mode.Pan or Mode.Disconnect;
    internal UiRect? Marquee { get; private set; }
    internal Wire? Preview { get; private set; }
    internal CanvasMap? Map { get; private set; }
    internal CanvasPort? Pending => pending;

    internal void UpdateMap(UiRect? area)
    {
        // Freeze the map transform during a drag even if the viewport
        // extends the world. Moving the transform would move the pointer.
        if (mode!=Mode.Map) Map=area is {Width:>8,Height:>8} r ? CanvasMap.Create(r,canvas) : null;
    }

    private CanvasPort? PortAt(double x,double y)
    {
        if (canvas.Frame.Hit(x,y) is not {Semantics.Role:"port"} node) return null;
        var p=canvas.Part(node);
        var b=canvas.Block(p.Index);
        int? output=p.Kind==PartKind.Output ? p.Row : b.Values || b.Inputs.Length>1 || b.Inputs[0]!="Вход" ? -1-p.Row : null;
        return new(b.Id,output);
    }

    internal void Press(double x,double y,bool right=false,bool shift=false,bool control=false)
    {
        if (Captured || !double.IsFinite(x) || !double.IsFinite(y)) return;
        source=canvas.Index;
        origin=canvas.View;
        startX=x; startY=y; dx=dy=0;
        horizontal=vertical=0;
        var (px,py)=origin.Viewport.Projection.ToLocal(x,y);
        if (!right && Map is {} map && map.Area.Contains(px,py))
        {
            var r=map.Projection.Map(origin.World);
            mapX=mapY=0;
            if (r.Contains(px,py)) { mapX=px-r.X-r.Width/2; mapY=py-r.Y-r.Height/2; }
            mode=Mode.Map;
            Move(x,y);
            return;
        }
        if (PortAt(x,y) is {} endpoint)
        {
            port=endpoint;
            mode=right ? Mode.Disconnect : Mode.Link;
            return;
        }
        pending=null;
        if (right) { mode=Mode.Pan; return; }
        before=canvas.Selection.ToArray();
        additive=shift || control;
        if (canvas.Frame.Hit(x,y) is not {Semantics.Role:"button"} node)
        {
            mode=Mode.Area;
            Move(x,y);
            return;
        }
        index=canvas.Part(node).Index;
        var b=source.Blocks[index];
        var (wx,wy)=origin.Pixels.ToLocal(x,y);
        double localX=wx-b.Box.X,localY=wy-b.Box.Y;
        horizontal=localX<=5 ? -1 : localX>=b.Box.Width-5 ? 1 : 0;
        vertical=localY<=5 ? -1 : localY>=b.Box.Height-5 ? 1 : 0;
        if (horizontal!=0 || vertical!=0)
        {
            mode=Mode.Resize;
            canvas.Motion=new(source,new HashSet<string>{b.Id});
            return;
        }
        canvas.Root.Input.Focus(node.Id);
        bool remove=control && canvas.Selection.Contains(b.Id);
        var ids=remove ? before.Where(id=>id!=b.Id) :
            additive ? before.Append(b.Id) :
            canvas.Selection.Contains(b.Id) ? before.Prepend(b.Id) : [b.Id];
        canvas.SetSelection(ids.Distinct());
        actions.Select(canvas.Selection.ToArray());
        if (!remove && localY<=33.5 && source==canvas.Index)
        {
            mode=Mode.Move;
            canvas.Motion=new(source,canvas.Selection);
        }
    }

    internal void Move(double x,double y)
    {
        if (!Captured || !double.IsFinite(x) || !double.IsFinite(y)) return;
        if (source!=canvas.Index) { Cancel(); return; }
        var (wx,wy)=origin.Pixels.ToLocal(x,y);
        double scale=origin.Pixels.Scale;
        dx=(x-startX)/scale; dy=(y-startY)/scale;
        switch (mode)
        {
            case Mode.Pan:
                actions.Camera(new(origin.Camera.X+dx*origin.Camera.Scale,origin.Camera.Y+dy*origin.Camera.Scale,origin.Camera.Scale));
                break;
            case Mode.Map when Map is {} map:
                var (px,py)=origin.Viewport.Projection.ToLocal(x,y);
                var (cx,cy)=map.Projection.ToLocal(px-mapX,py-mapY);
                var size=origin.Viewport.LogicalSize;
                var w=map.World;
                actions.Camera(new(size.Width/2-Math.Clamp(cx,w.X,w.X+w.Width)*origin.Camera.Scale,
                    size.Height/2-Math.Clamp(cy,w.Y,w.Y+w.Height)*origin.Camera.Scale,origin.Camera.Scale));
                break;
            case Mode.Move:
            case Mode.Resize:
                canvas.Motion!.Update(dx,dy,horizontal,vertical);
                break;
            case Mode.Area:
                var rect=new UiRect(Math.Min(wx,wx-dx),Math.Min(wy,wy-dy),Math.Abs(dx),Math.Abs(dy));
                Marquee=rect;
                var selected=source!.Blocks.Where(b=>b.Box.X<=rect.X+rect.Width && b.Box.X+b.Box.Width>=rect.X &&
                    b.Box.Y<=rect.Y+rect.Height && b.Box.Y+b.Box.Height>=rect.Y).Select(b=>b.Id);
                canvas.SetSelection(additive ? before.Concat(selected) : selected);
                break;
            case Mode.Link:
                if (Preview==null && Math.Max(Math.Abs(dx),Math.Abs(dy))*origin.Camera.Scale<4) break;
                var block=source!.Blocks.First(b=>b.Id==port.Id);
                Preview=port.Output is >=0 and int row
                    ? new(block.Box.X+block.Box.Width,block.Anchor(row,true),wx,wy,0xff708090)
                    : new(wx,wy,block.Box.X,block.Anchor(-1-(port.Output ?? -1),false),0xff708090);
                break;
        }
    }

    internal void Release(double x,double y,bool right=false)
    {
        if (!Captured || right!=Right || !double.IsFinite(x) || !double.IsFinite(y)) return;
        Move(x,y);
        Finish(PortAt(x,y),false);
    }

    internal void LostCapture()
    {
        // WPF commits the last move/resize sample on capture loss. A
        // connection or removal requires an actual matching button-up.
        Finish(null,true);
        pending=null;
    }

    private void Finish(CanvasPort? target,bool lost)
    {
        if (source!=canvas.Index) { Cancel(); return; }
        var completed=mode;
        bool dragged=Preview!=null;
        var motion=canvas.Motion;
        // A commit can synchronously tear down the old controls and emit
        // LostCapture. Retire this gesture before calling the editor.
        mode=Mode.Idle;
        canvas.Motion=null; Marquee=null; Preview=null;
        switch (completed)
        {
            case Mode.Move when dx!=0 || dy!=0:
                actions.Move(dx,dy);
                break;
            case Mode.Resize:
                var b=motion!.Block(index);
                if (b.Box!=source!.Blocks[index].Box) actions.Resize(b.Id,b.Box);
                break;
            case Mode.Area: actions.Select(canvas.Selection.ToArray()); break;
            case Mode.Disconnect when !lost && target==port && (port.Output>=0 ||
                source!.Blocks.Any(b=>b.Id==port.Id && b.Values && b.Sources.Any(s=>s.Row==-1-port.Output))):
                actions.Disconnect(port);
                break;
            case Mode.Link when !lost:
                var first=pending;
                pending=null;
                if (dragged && target is {} end && end!=port) actions.Connect(port,end);
                else if (!dragged && port.Output>=0) pending=port;
                else if (!dragged && first is {} start) actions.Connect(start,port);
                break;
        }
    }

    internal void Cancel()
    {
        if (mode==Mode.Area && source==canvas.Index) canvas.SetSelection(before);
        mode=Mode.Idle;
        canvas.Motion=null; Marquee=null; Preview=null; pending=null;
    }
}
