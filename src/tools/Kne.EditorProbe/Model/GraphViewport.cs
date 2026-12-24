// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using Lidara.UI.Controls;
using Lidara.UI.Core;

namespace Kne.EditorProbe;

// Only the placement belongs to the canvas. Activation, keyboard focus,
// hit testing and paint all use the same controls as the inspector.
internal sealed class GraphViewport
{
    private sealed class Position : UiComponent<UiVisual>
    {
        protected override UiVisual Describe() => Parameters;
    }

    private readonly UiControls controls = new(UiTheme.Dark);
    private readonly Dictionary<(int X,int Y),List<(int Order,GraphNode Node)>> buckets = [];
    internal const double Width = 260, Height = 108;
    private static int Cell(double x) => (int)Math.Floor(x/320);
    internal int Candidates { get; private set; }
    internal string? Selected { get; private set; }

    internal GraphViewport(IReadOnlyList<GraphNode> nodes)
    {
        // Index once when binding this static document. Pan/zoom only visit
        // buckets that could contain a visible block's upper left corner.
        for (int i=0;i<nodes.Count;i++)
        {
            var n = nodes[i];
            var cell = (Cell(n.X),Cell(n.Y));
            if (!buckets.TryGetValue(cell,out var group)) buckets.Add(cell,group=[]);
            group.Add((i,n));
        }
    }

    internal UiElement Describe(UiSize size,UiTransform camera)
    {
        if (!double.IsFinite(camera.Scale) || camera.Scale is < .5 or > 2)
            throw new ArgumentOutOfRangeException(nameof(camera));
        var (left,top) = camera.ToLocal(0,0);
        UiRect area = new(left,top,size.Width/camera.Scale,size.Height/camera.Scale);
        Candidates = 0;
        var visible = new List<(int Order,GraphNode Node)>();
        for (int y=Cell(top-Height);y<=Cell(top+area.Height);y++)
        for (int x=Cell(left-Width);x<=Cell(left+area.Width);x++)
        {
            if (!buckets.TryGetValue((x,y),out var group)) continue;
            Candidates += group.Count;
            foreach (var item in group)
                if (!area.Intersect(new(item.Node.X,item.Node.Y,Width,Height)).IsEmpty)
                    visible.Add(item);
        }

        // Preserve document paint order across cell boundaries. No overscan:
        // leaving the viewport invalidates focus and pointer capture on accept.
        var blocks = visible.OrderBy(item=>item.Order).Select(item=>
        {
            var n = item.Node;
            var caption = n.Kind switch
            {
                ScriptNodeKind.Start => "Начало",
                ScriptNodeKind.End => "Конец",
                _ => "Реплика · "+n.Text
            };
            var box = camera.Map(new(n.X,n.Y,Width,Height));
            return UiElement.Create<Position,UiVisual>("block-"+n.Id,
                new(new(Width:Width,Height:Height),new(box.X,box.Y,camera.Scale)),
                controls.Button("select-"+n.Id,caption,()=>Selected=n.Id,primary:Selected==n.Id));
        }).ToArray();
        return controls.Panel("canvas",new(),controls.Theme.Canvas,blocks);
    }
}
