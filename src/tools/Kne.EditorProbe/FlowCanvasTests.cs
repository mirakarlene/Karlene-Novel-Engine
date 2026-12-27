// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using KNE;
using KNE.Editor.UI;
using Lidara.UI.Core;
using Xunit;

namespace Kne.EditorProbe;

public sealed class FlowCanvasTests
{
    private static CanvasBlock[] Blocks(int count)
    {
        var nodes=count==203 ? GraphDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory,"references","D.knegraph"))).Nodes.ToArray() : Fixtures.Source(count);
        Assert.Equal(count,nodes.Length);
        return nodes.Select(n=>new CanvasBlock(n.Id,new(n.X,n.Y,n.Width,n.Height ?? 136),
            n.Kind.ToString(),n.Text,0xff808080,false,n.Kind==ScriptNodeKind.Start ? [] : ["Вход"],
            n.Outputs().Select(p=>(p.Label,p.Target,0)).ToArray())).ToArray();
    }

    [Theory]
    [InlineData(203)]
    [InlineData(1000)]
    public void CameraMatchesFullScanAndReversePicking(int count)
    {
        var blocks=Blocks(count);
        var index=new CanvasIndex(blocks);
        using var canvas=new FlowCanvas(index);
        foreach (int dpi in new[]{96,120,144,192})
        foreach (double zoom in new[]{.4,.75,1,1.5})
        foreach (int pan in new[]{0,210,1770,4300})
        {
            CanvasView view=new(new(1111,623,dpi),new(14.25-pan,-pan*.5,zoom));
            canvas.Update(view);
            var expected=blocks.Where(n=>!view.World.Intersect(n.Box).IsEmpty).ToArray();
            Assert.Equal(expected.Select(b=>b.Id),canvas.Frame.Nodes.Where(n=>n.Semantics.Role=="button").Select(n=>n.Semantics.Value));
            Assert.Equal(Enumerable.Range(0,index.Wires.Length).Where(i=>index.Wires[i].Visible(view.World)),canvas.VisibleLinks);
            Assert.All(canvas.Frame.Nodes,n=>Assert.False(n.Visible.IsEmpty));
            foreach (var b in expected)
            {
                var physical=view.Pixels.Map(b.Box);
                var (x,y)=view.Pixels.ToLocal(physical.X,physical.Y);
                Assert.Equal(b.Box.X,x,8);
                Assert.Equal(b.Box.Y,y,8);
                var node=canvas.Frame.Nodes.Single(n=>n.Key=="Card/0/"+b.Id);
                Assert.Equal(physical.X,node.Bounds.X,7);
                Assert.Equal(physical.Y,node.Bounds.Y,7);
                double px=node.Visible.X+node.Visible.Width/2, py=node.Visible.Y+node.Visible.Height/2;
                if (canvas.Frame.Hit(px,py) is { Semantics.Role:"port" }) continue;
                Assert.Equal(expected.Last(c=>view.Pixels.Map(c.Box).Contains(px,py)).Id,
                    canvas.Frame.Hit(px,py)?.Semantics.Value);
            }
        }
        Assert.Throws<ArgumentOutOfRangeException>(()=>canvas.Update(new(new(600,300),new(0,0,0))));
    }

    [Fact]
    public void CurvesAndOuterPortsSurviveClippedCards()
    {
        var blocks=Blocks(203)[..2];
        blocks[0]=blocks[0] with { Box=new(-350,0,210,136) };
        blocks[1]=blocks[1] with { Box=new(500,0,210,136) };
        using var canvas=new FlowCanvas(new(blocks));
        canvas.Update(new(new(320,180),new(0,0,1)));
        Assert.Equal(0,canvas.VisibleCards);
        Assert.Single(canvas.VisibleLinks);
        Assert.Single(canvas.Frame.Commands);
        canvas.Update(new(new(320,180),new(135,0,1)));
        Assert.Contains(canvas.Frame.Nodes,n=>n.Key=="Output/0/start" && n.Visible.Width==6);
        Assert.DoesNotContain(canvas.Frame.Nodes,n=>n.Key=="Card/0/start");
        var backwards=new Wire(1000,0,-1000,800,0);
        Assert.True(backwards.Visible(new(-10,390,20,20)));
        Assert.False(backwards.Visible(new(0,0,20,20)));
        Assert.True(new Wire(0,0,0,0,0).Visible(new(16,-1,2,2)));
    }

    private static CanvasBlock[] ConnectedLimit()
    {
        var blocks=Blocks(1000);
        for (int i=0;i<blocks.Length-1;i++)
            blocks[i]=blocks[i] with { Outputs=[("Далее",blocks[i+1].Id,0)] };
        return blocks;
    }

    [Fact]
    public void ConnectedLimitKeepsEverySampledPointAndOnlyVisibleLabels()
    {
        var blocks=ConnectedLimit();
        var index=new CanvasIndex(blocks);
        Assert.Equal(999,index.Wires.Length);
        using var canvas=new FlowCanvas(index);
        foreach (var pan in new[]{(0,0),(300,230),(2000,1290),(7300,2300),(11500,4800)})
        {
            CanvasView view=new(new(900,600,120),new(-pan.Item1,-pan.Item2,1));
            canvas.Update(view);
            var keys=canvas.Frame.Nodes.Select(n=>n.Key).ToHashSet();
            foreach (var block in blocks[..^1])
            {
                var b=block.Box;
                var y=block.Anchor(0,true);
                Assert.Equal(!view.World.Intersect(new(b.X+20,y-10,b.Width-34,20)).IsEmpty,
                    keys.Contains("OutputLabel/0/"+block.Id));
                Assert.Equal(!view.World.Intersect(new(b.X+b.Width-11,y-11,22,22)).IsEmpty,
                    keys.Contains("Output/0/"+block.Id));
            }
            // Independent polynomial oracle. In particular, row wraps run
            // backwards through the viewport with both endpoints far away.
            for (int i=0;i<index.Wires.Length;i++)
            {
                var w=index.Wires[i];
                for (int step=0;step<=100;step++)
                {
                    double t=step/100d,u=1-t;
                    double x=u*u*u*w.X+3*t*u*u*(w.X+w.Bend)+3*t*t*u*(w.Right-w.Bend)+t*t*t*w.Right;
                    double y=u*u*(u+3*t)*w.Y+t*t*(3*u+t)*w.Bottom;
                    if (!view.World.Contains(x,y)) continue;
                    Assert.Contains(i,canvas.VisibleLinks);
                    break;
                }
            }
        }
    }

    [Fact]
    public void SelectionUsesIdentityAndSurvivesRecycling()
    {
        var blocks=Blocks(203)[..3];
        blocks[2]=blocks[2] with {Box=blocks[0].Box};
        using var canvas=new FlowCanvas(new(blocks));
        CanvasView view=new(new(900,600,144),new(-24,17,1.25));
        canvas.Update(view);
        var input=canvas.Root.Input;
        Assert.True(input.Press(110,140));
        Assert.True(input.Release(110,140));
        Assert.Equal("line1",canvas.Selected);
        Assert.True(input.Key(UiKey.Tab));
        Assert.True(input.Key(UiKey.Enter));
        Assert.Equal("start",canvas.Selected);
        Assert.True(input.Key(UiKey.Tab,shift:true));
        Assert.True(input.Key(UiKey.Space));
        Assert.Equal("line1",canvas.Selected);
        Assert.True(input.Press(110,140));
        canvas.Update(view with {Camera=new(-5000,0,1)});
        Assert.False(input.Release(110,140));
        Assert.Equal(0,input.Captured);
        canvas.Update(view);
        Assert.True(canvas.Frame.Nodes.Single(n=>n.Key=="Card/0/line1").Semantics.Selected);
        Assert.False(canvas.Root.TryPresent());
    }

    [Fact]
    public void RecordIndexAndVisibleWorkSeparately()
    {
        var report=new List<string>{"count,wires,buildUs,indexAllocated,indexBytes,step,visible,links,candidates,live,commands,created,reused,measured,allocated,us"};
        int[] Run(int count,bool connected=false)
        {
            var blocks=connected ? ConnectedLimit() : Blocks(count);
            long start=Stopwatch.GetTimestamp(), bytes=GC.GetAllocatedBytesForCurrentThread();
            var index=new CanvasIndex(blocks);
            long allocated=GC.GetAllocatedBytesForCurrentThread()-bytes;
            long time=(long)Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            using var canvas=new FlowCanvas(index);
            var work=new List<int>();
            for (int step=0;step<40;step++)
            {
                var prev=canvas.Root.Statistics;
                long measured=canvas.Root.LayoutStatistics.Measured;
                start=Stopwatch.GetTimestamp();
                bytes=GC.GetAllocatedBytesForCurrentThread();
                canvas.Update(new(new(1200,765,144),new(-step*16,-60,1)));
                long delta=GC.GetAllocatedBytesForCurrentThread()-bytes;
                long us=(long)Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                var stats=canvas.Root.Statistics;
                int live=canvas.Frame.Nodes.Count;
                work.Add(live);
                report.Add($"{count},{index.Wires.Length},{time},{allocated},{index.IndexBytes},{step},{canvas.VisibleCards},{canvas.VisibleLinks.Count},{index.Candidates},{live},{canvas.Frame.Commands.Count},{stats.Created-prev.Created},{stats.Reused-prev.Reused},{canvas.Root.LayoutStatistics.Measured-measured},{delta},{us}");
                Assert.True(index.Candidates<count);
                Assert.Equal(live,stats.Created-stats.Detached);
                if (step>0) Assert.True(stats.Reused>prev.Reused);
            }
            return work.ToArray();
        }
        Run(203);
        Run(1000,connected:true);
        Assert.Equal(Run(1000),Run(2000));
        if (Environment.GetEnvironmentVariable("KNE_CANVAS_REPORT") is {Length:>0} folder)
            File.WriteAllLines(Path.Combine(folder,"work.csv"),report);
    }
}
