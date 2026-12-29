// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

// Read-only view of a single document revision. Never hold live editor
// controls in the spatial index or use document order as node identity.
internal sealed record CanvasBlock(string Id, UiRect Box, string Title, string Summary, uint Color,
    bool DarkTitle, string[] Inputs, (string Label, string? Target, int Input)[] Outputs)
{
    // Flow links live on outputs. Shader inputs own their sources, so a
    // single visible output can feed several independent destination rows.
    internal (int Row,string Source,int Output)[] Sources { get; init; }=[];
    internal string? Badge { get; init; }
    internal bool Values { get; init; }
    internal bool ShaderHeader { get; init; }
    internal uint PortColor => Inputs.Length==0 || Color==0xffffffff ? 0xff708090 : Color;
    internal double Anchor(int row, bool output)
    {
        int count = Values ? Math.Max(Outputs.Length,Inputs.Length) : output ? Outputs.Length : Inputs.Length;
        return Box.Y + 78.5 + Math.Max(20, Box.Height - 81) * (row + .5) / Math.Max(1, count);
    }
}

internal readonly record struct Wire(double X, double Y, double Right, double Bottom, uint Color)
{
    internal double Bend => Math.Max(65, Math.Abs(Right-X)*.48);

    // A convex hull includes both control points, even when a backwards
    // connection overshoots both endpoints. Allow for the end arrow.
    internal UiRect Bounds
    {
        get
        {
            double left = Math.Min(X, Right-Bend);
            return new(left-2, Math.Min(Y,Bottom)-5, Math.Max(X+Bend,Right)-left+4, Math.Abs(Y-Bottom)+10);
        }
    }

    internal bool Visible(UiRect view)
    {
        if (view.Intersect(Bounds).IsEmpty) return false;
        if (!view.Intersect(new(Right-10,Bottom-5,10,10)).IsEmpty) return true;
        // Cull empty parts of a large hull. De Casteljau subdivision is
        // conservative at the stroke boundary and never relies on node visibility.
        return Cross(X,Y, X+Bend,Y, Right-Bend,Bottom, Right,Bottom, 0);

        bool Cross(double ax,double ay,double bx,double by,double cx,double cy,double dx,double dy,int depth)
        {
            double x0 = Math.Min(Math.Min(ax,bx),Math.Min(cx,dx)), x1 = Math.Max(Math.Max(ax,bx),Math.Max(cx,dx));
            double y0 = Math.Min(ay,dy), y1 = Math.Max(ay,dy);
            if (x1+2 <= view.X || x0-2 >= view.X+view.Width ||
                y1+2 <= view.Y || y0-2 >= view.Y+view.Height) return false;
            if (view.Contains(ax,ay) || view.Contains(dx,dy) || depth == 18 || x1-x0 < .25 && y1-y0 < .25 ||
                x0-2 >= view.X && x1+2 <= view.X+view.Width ||
                y0-2 >= view.Y && y1+2 <= view.Y+view.Height &&
                Math.Min(ax,dx) < view.X+view.Width && Math.Max(ax,dx) > view.X) return true;
            double ex=(ax+bx)/2, ey=(ay+by)/2, fx=(bx+cx)/2, fy=(by+cy)/2, gx=(cx+dx)/2, gy=(cy+dy)/2;
            double hx=(ex+fx)/2, hy=(ey+fy)/2, ix=(fx+gx)/2, iy=(fy+gy)/2, mx=(hx+ix)/2, my=(hy+iy)/2;
            return Cross(ax,ay,ex,ey,hx,hy,mx,my,depth+1) || Cross(mx,my,ix,iy,gx,gy,dx,dy,depth+1);
        }
    }
}

internal sealed class CanvasIndex
{
    internal readonly record struct Item(int Order, UiRect Bounds, bool Link);
    private readonly record struct Branch(UiRect Bounds, int Start, int Count, int Right);
    private readonly Item[] items;
    private readonly List<Branch> branches = [];
    internal CanvasBlock[] Blocks { get; }
    internal Wire[] Wires { get; }
    // Wire order is stable for the lifetime of a snapshot. Preserve the
    // endpoint rows so dragging can update just the incident curves.
    internal readonly record struct Ends(int From,int Output,int To,int Input);
    internal Ends[] Connections { get; }
    internal int Candidates { get; private set; }
    // Capacity includes reserved space. Report the retained array payload
    // separately from transient construction work and document strings.
    internal int IndexBytes =>
        System.Runtime.CompilerServices.Unsafe.SizeOf<Item>()*items.Length +
        System.Runtime.CompilerServices.Unsafe.SizeOf<Branch>()*branches.Capacity +
        System.Runtime.CompilerServices.Unsafe.SizeOf<Wire>()*Wires.Length +
        System.Runtime.CompilerServices.Unsafe.SizeOf<Ends>()*Connections.Length;

    internal CanvasIndex(CanvasBlock[] blocks)
    {
        Blocks = blocks;
        var byId = Enumerable.Range(0,blocks.Length).ToDictionary(i=>blocks[i].Id, StringComparer.Ordinal);
        var connections = new List<Ends>();
        var wires = new List<Wire>();
        var entries = new List<Item>();
        void Link(int from,int output,int to,int input)
        {
            var start=blocks[from];
            var end=blocks[to];
            connections.Add(new(from,output,to,input));
            var wire=new Wire(start.Box.X+start.Box.Width,start.Anchor(output,true),
                end.Box.X,end.Anchor(input,false),start.PortColor);
            entries.Add(new(wires.Count,wire.Bounds,true));
            wires.Add(wire);
        }
        for (int i=0; i<blocks.Length; i++)
        {
            var b=blocks[i];
            var r=b.Box;
            // Port centres lie on the two vertical edges. Index the outside
            // halves too, including a port whose owning card is offscreen.
            int rows=Math.Max(b.Inputs.Length,b.Outputs.Length);
            double bottom=rows==0 ? 0 : b.Anchor(rows-1,b.Outputs.Length==rows)+11-r.Y;
            entries.Add(new(i,new(r.X-11,r.Y,r.Width+22,Math.Max(78.5,Math.Max(r.Height,bottom))),false));
            for (int j=0; j<b.Outputs.Length; j++)
            {
                var (_,id,input)=b.Outputs[j];
                if (id == null || !byId.TryGetValue(id,out int to)) continue;
                Link(i,j,to,input);
            }
            // Invalid draft links remain compiler diagnostics. The view
            // must still open and allow navigation to the offending node.
            foreach (var (row,source,output) in b.Sources)
                if (byId.TryGetValue(source,out int from) && (uint)output<blocks[from].Outputs.Length &&
                    (uint)row<b.Inputs.Length) Link(from,output,i,row);
        }
        Wires = wires.ToArray();
        Connections = connections.ToArray();
        items = entries.ToArray();
        if (items.Length > 0) Build(0,items.Length);
    }

    // One entry per object. A long wire cannot allocate a row of grid
    // buckets proportional to the distance between two authored blocks.
    private int Build(int start,int count)
    {
        double x=double.PositiveInfinity,y=x,right=double.NegativeInfinity,bottom=right;
        for (int i=start;i<start+count;i++)
        {
            var r=items[i].Bounds;
            x=Math.Min(x,r.X); y=Math.Min(y,r.Y);
            right=Math.Max(right,r.X+r.Width); bottom=Math.Max(bottom,r.Y+r.Height);
        }
        int index=branches.Count, next=-1;
        branches.Add(default);
        if (count>8)
        {
            bool horizontal=right-x>bottom-y;
            double Center(UiRect r) => horizontal ? r.X+r.Width/2 : r.Y+r.Height/2;
            Array.Sort(items,start,count,Comparer<Item>.Create((a,b)=>Center(a.Bounds).CompareTo(Center(b.Bounds))));
            Build(start,count/2);
            next=Build(start+count/2,count-count/2);
        }
        branches[index]=new(new(x,y,right-x,bottom-y),start,count,next);
        return index;
    }

    internal void Query(UiRect view,List<int> cards,List<int> links)
    {
        Candidates=0;
        cards.Clear(); links.Clear();
        if (branches.Count>0 && !view.IsEmpty) Visit(0);
        // Keep WPF's z-order: wires behind cards, last authored card on top.
        cards.Sort(); links.Sort();
        void Visit(int index)
        {
            var branch=branches[index];
            if (view.Intersect(branch.Bounds).IsEmpty) return;
            if (branch.Right>=0) { Visit(index+1); Visit(branch.Right); return; }
            Candidates+=branch.Count;
            for (int i=branch.Start;i<branch.Start+branch.Count;i++)
            {
                var item=items[i];
                if (item.Link)
                {
                    if (Wires[item.Order].Visible(view)) links.Add(item.Order);
                }
                else if (!view.Intersect(item.Bounds).IsEmpty) cards.Add(item.Order);
            }
        }
    }
}
