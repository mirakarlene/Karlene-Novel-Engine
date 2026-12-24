// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using static Kne.EditorProbe.Fixtures;
using Lidara.UI.Controls;
using Lidara.UI.Core;
using Xunit;

namespace Kne.EditorProbe;

public sealed class VirtualizationTests
{
    private sealed record Work(string Step,int Visible,int Reused,int Created,int Detached,int Candidates,int Live,long Measured);

    private sealed class Counter(Probe probe)
    {
        private Dictionary<string,long> previous = [];
        private long measured = probe.Root.LayoutStatistics.Measured;
        internal List<Work> Samples { get; } = [];

        internal void Record(string step,string prefix,int candidates)
        {
            var frame = probe.Frame;
            var items = frame.Nodes.Where(n=>n.Key.StartsWith(prefix,StringComparison.Ordinal)).ToArray();
            Assert.All(items,n=>Assert.False(n.Visible.IsEmpty));
            int reused = items.Count(n=>previous.GetValueOrDefault(n.Key)==n.Id);
            Assert.Equal(items.Count(n=>previous.ContainsKey(n.Key)),reused);
            long now = probe.Root.LayoutStatistics.Measured;
            Samples.Add(new(step,items.Length,reused,items.Length-reused,previous.Count-reused,candidates,
                frame.Nodes.Count,now-measured));
            previous = items.ToDictionary(n=>n.Key,n=>n.Id);
            measured = now;
            Assert.False(probe.Root.TryPresent());
        }

        internal void Save(string name)
        {
            if (Environment.GetEnvironmentVariable("KNE_EDITOR_PROBE") is not { Length:>0 } path) return;
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path,name+".json"),JsonSerializer.Serialize(Samples));
        }
    }

    [Theory]
    [InlineData(640)]
    [InlineData(1280)]
    public void PanAndZoomOnlyMaterializeIntersectingBlocks(int size)
    {
        var original = Run(1000);
        Assert.Equal(original,Run(2000));

        List<Work> Run(int count)
        {
            using var p = new Probe(size);
            var samples = new Counter(p);
            var source = Source(count);
            var graph = new GraphViewport(source);
            var bounds = new UiRect(0,0,p.View.PixelWidth,p.View.PixelHeight);
            void Show(string name,UiTransform transform)
            {
                p.Root.SetContent(graph.Describe(p.View.LogicalSize,transform));
                Assert.True(p.Root.TryPresent());
                samples.Record(name,"block-",graph.Candidates);
                // Only the oracle may enumerate the entire source. Check exact
                // identities and painted extents, not a self-reported count.
                var expected = source.Select(n=>(n.Id,Box:p.View.Projection.Map(transform.Map(
                    new(n.X,n.Y,GraphViewport.Width,GraphViewport.Height))).Intersect(bounds)))
                    .Where(n=>!n.Box.IsEmpty).ToArray();
                var actual = p.Frame.Nodes.Where(n=>n.Key.StartsWith("block-")).ToArray();
                Assert.Equal(expected.Select(n=>"block-"+n.Id),actual.Select(n=>n.Key));
                for (int i=0;i<actual.Length;i++) Assert.Equal(expected[i].Box,actual[i].Visible);
                Assert.InRange(graph.Candidates,actual.Length,160);
                Assert.Equal(1+actual.Length*2,p.Frame.Nodes.Count);
            }
            Show("open",new(0,0,1));
            if (count==1000) p.Capture($"{size}-graph");
            var point = p.Center("select-start");
            Assert.True(p.Input.Press(point.X,point.Y));
            Show("pan",new(-320,-220,1));
            Assert.Equal(0,p.Input.Captured);
            Assert.Equal(0,p.Input.Focused);
            Assert.False(p.Input.Release(point.X,point.Y));
            Assert.Null(graph.Selected);
            Assert.True(samples.Samples[^1].Reused>0);
            Show("zoom",new(-180,-90,.75));
            var pos = p.Center("select-dialogue");
            Assert.True(p.Input.Press(pos.X,pos.Y) && p.Input.Release(pos.X,pos.Y));
            Assert.Equal("dialogue",graph.Selected);
            Show("selected",new(-180,-90,.75));
            Assert.Equal(0,samples.Samples[^1].Created);
            Assert.Equal(0,samples.Samples[^1].Measured);
            Show("far",new(-7000,-3100,1.25));
            Show("reset",new(0,0,1));
            samples.Save($"graph-{size}-{count}");
            return samples.Samples;
        }
    }

    [Theory]
    [InlineData(640)]
    [InlineData(1280)]
    public void ListRequestsOnlyItsVisibleRows(int size)
    {
        var normal = Run(10000);
        Assert.Equal(normal,Run(20000));

        List<Work> Run(int count)
        {
            using var p = new Probe(size,list:true);
            var counter = new Counter(p);
            var controls = new UiControls(UiTheme.Light);
            int page = (int)((p.View.LogicalSize.Height-4)/32);
            var state = new UiListState(1234-page/2,1234);
            void Show(string name)
            {
                int reads = 0;
                var list = controls.VirtualList("rows","Строки",count,page,
                    i=>{ reads++; return new("row-"+i,$"Sample {i:D5}"); },state,next=>state=next);
                p.Root.SetContent(controls.Panel("sample",new(),controls.Theme.Canvas,list));
                Assert.True(p.Root.TryPresent());
                counter.Record(name,"row-",reads);
                Assert.Equal(page,reads);
                Assert.Equal(page+2,p.Frame.Nodes.Count);
                Assert.Equal(Enumerable.Range(state.First,page).Select(i=>"row-"+i),
                    p.Frame.Nodes.Where(n=>n.Semantics.Role=="row").Select(n=>n.Key));
            }
            Show("open");
            if (count==10000) p.Capture($"{size}-list");
            var (x,y) = p.Center("row-"+state.First);
            Assert.True(p.Input.Press(x,y));
            Assert.True(p.Input.Wheel(x,y,1));
            Show("wheel");
            Assert.Equal(page-1,counter.Samples[^1].Reused);
            Assert.Equal(0,p.Input.Captured);
            Assert.False(p.Input.Release(x,y));
            Assert.Equal(1234,state.Selected);
            Assert.Equal(p.Node("rows").Id,p.Input.Focused);
            Assert.True(p.Input.Key(UiKey.End));
            Show("end");
            Assert.Equal(count-1,state.Selected);
            Assert.True(p.Input.Key(UiKey.Home));
            Show("home");
            Assert.Equal(0,state.Selected);
            counter.Save($"list-{size}-{count}");
            return counter.Samples;
        }
    }
}
