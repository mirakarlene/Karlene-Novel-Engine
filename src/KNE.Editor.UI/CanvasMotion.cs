// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

// A transient overlay on an immutable revision. Build the neighbourhood
// once per press. No serialization or history entry on pointer motion.
internal sealed class CanvasMotion
{
    private readonly CanvasIndex source;
    private readonly Dictionary<int,CanvasBlock> moved=[];
    private readonly Dictionary<int,Wire> incident=[];
    private readonly int[] blocks, wires;

    internal CanvasMotion(CanvasIndex source,IReadOnlySet<string> ids)
    {
        this.source=source;
        for (int i=0;i<source.Blocks.Length;i++)
            if (ids.Contains(source.Blocks[i].Id)) moved.Add(i,source.Blocks[i]);
        for (int i=0;i<source.Connections.Length;i++)
        {
            var ends=source.Connections[i];
            if (moved.ContainsKey(ends.From) || moved.ContainsKey(ends.To)) incident.Add(i,source.Wires[i]);
        }
        blocks=moved.Keys.ToArray();
        wires=incident.Keys.ToArray();
    }

    internal CanvasBlock Block(int i) => moved.TryGetValue(i,out var block) ? block : source.Blocks[i];
    internal Wire Link(int i) => incident.TryGetValue(i,out var wire) ? wire : source.Wires[i];

    internal void Update(double dx,double dy,int horizontal,int vertical)
    {
        foreach (int i in blocks)
        {
            var b=source.Blocks[i];
            var r=b.Box;
            double width=Math.Clamp(r.Width+dx*horizontal,160,4096);
            double height=Math.Clamp(r.Height+dy*vertical,100,4096);
            bool resize=horizontal!=0 || vertical!=0;
            double x=r.X+(resize ? horizontal<0 ? r.Width-width : 0 : dx);
            double y=r.Y+(resize ? vertical<0 ? r.Height-height : 0 : dy);
            moved[i]=b with {Box=new(Math.Clamp(x,-1e9,1e9),Math.Clamp(y,-1e9,1e9),
                resize ? width : r.Width,resize ? height : r.Height)};
        }
        foreach (int i in wires)
        {
            var e=source.Connections[i];
            var from=Block(e.From);
            var to=Block(e.To);
            incident[i]=new(from.Box.X+from.Box.Width,from.Anchor(e.Output,true),
                to.Box.X,to.Anchor(e.Input,false),source.Wires[i].Color);
        }
    }

    internal void Include(UiRect view,List<int> cards,List<int> links)
    {
        // Old bounds may have left the viewport, or a moved wire may
        // cross it for the first time. Preserve document z-order.
        cards.RemoveAll(moved.ContainsKey);
        links.RemoveAll(incident.ContainsKey);
        foreach (int i in blocks)
        {
            var r=moved[i].Box;
            if (!view.Intersect(new(r.X-11,r.Y,r.Width+22,r.Height+11)).IsEmpty) cards.Add(i);
        }
        foreach (int i in wires) if (incident[i].Visible(view)) links.Add(i);
        cards.Sort();
        links.Sort();
    }
}

internal readonly record struct CanvasMap(UiRect Area, UiTransform Projection, UiRect World)
{
    internal static CanvasMap Create(UiRect area,FlowCanvas canvas)
    {
        var visible=canvas.View.World;
        double x=visible.X, y=visible.Y, end=x+visible.Width, bottom=y+visible.Height;
        for (int i=0;i<canvas.Index.Blocks.Length;i++)
        {
            var b=canvas.Block(i).Box;
            x=Math.Min(x,b.X); y=Math.Min(y,b.Y);
            end=Math.Max(end,b.X+b.Width); bottom=Math.Max(bottom,b.Y+b.Height);
        }
        var world=new UiRect(x-45,y-45,end-x+90,bottom-y+90);
        double scale=Math.Min((area.Width-8)/world.Width,(area.Height-8)/world.Height);
        return new(area,new(area.X+(area.Width-world.Width*scale)/2-world.X*scale,
            area.Y+(area.Height-world.Height*scale)/2-world.Y*scale,scale),world);
    }
}
