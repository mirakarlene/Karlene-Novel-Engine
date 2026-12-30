// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Editor.UI;
using Lidara.UI.Core;
using Xunit;

namespace Kne.EditorProbe;

public sealed class CanvasEditingTests
{
    private sealed class Sink : ICanvasActions
    {
        internal readonly List<string> Calls=[];
        internal UiTransform View;
        public void Select(string[] ids) => Calls.Add(string.Join(",",ids));
        public void Move(double x,double y) => Calls.Add($"move {x} {y}");
        public void Resize(string id,UiRect area) => Calls.Add($"size {id} {area.Width}");
        public void Connect(CanvasPort a,CanvasPort b) => Calls.Add($"{a.Id}->{b.Id}");
        public void Disconnect(CanvasPort p) => Calls.Add($"remove {p.Id}");
        public void Camera(UiTransform camera) => View=camera;
    }
    private static CanvasIndex Index() => new([
        new("a",new(40,40,210,136),"A","",0,false,[],[("next","b",0)]),
        new("b",new(400,40,210,136),"B","",0,false,["Вход"],[("next",null,0)]),
        new("c",new(400,260,210,136),"C","",0,false,["Вход"],[])
    ]);

    [Theory]
    [InlineData(96,1)]
    [InlineData(144,.5)]
    [InlineData(192,1.25)]
    public void OneGestureOneCommit(int dpi,double zoom)
    {
        using var c=new FlowCanvas(Index());
        var sink=new Sink();
        var g=new CanvasGestures(c,sink);
        var v=new CanvasView(new(1800,1200,dpi),new(14,11,zoom));
        c.Update(v);
        double X(double x)=>v.Pixels.X+x*v.Pixels.Scale;
        double Y(double y)=>v.Pixels.Y+y*v.Pixels.Scale;
        g.Press(X(30),Y(30)); g.Move(X(550),Y(170)); c.Update(v);
        Assert.Equal(2,c.Frame.Nodes.Count(n=>n.Semantics.Selected==true));
        g.Release(X(550),Y(170));
        g.Press(X(56),Y(56));
        for (int i=1;i<=80;i++) g.Move(X(56+i),Y(56+i));
        c.Update(v);
        Assert.Equal(120,c.Block(0).Box.X);
        Assert.Equal(330,c.Link(0).X);
        Assert.Equal(480,c.Link(0).Right);
        Assert.Equal(40,c.Index.Blocks[0].Box.X);
        g.LostCapture(); g.Release(X(140),Y(140)); g.LostCapture();
        Assert.Equal(["a,b","a,b","move 80 80"],sink.Calls);
        c.Update(v);
        g.Press(X(249),Y(85)); g.Release(X(299),Y(85));
        Assert.Equal("size a 260",sink.Calls.Last());
        g.Press(X(425),Y(320),shift:true);
        g.Press(X(440),Y(100),control:true);
        Assert.Equal("a,c",sink.Calls.Last());
        g.Press(X(62),Y(62)); g.Move(X(152),Y(152));
        c.Replace(Index()); c.Update(v);
        g.LostCapture();
        Assert.Equal("a,c",sink.Calls.Last());
    }

    [Fact]
    public void MovingCardOutsideLargeGraphViewportKeepsCrossingWireUntilCancel()
    {
        var blocks=Enumerable.Range(0,1000).Select(i=>new CanvasBlock(i.ToString(),
            new(40+600*i,40,210,136),"Block","",0,false,["Вход"],
            i==999 ? [] : [("next",(i+1).ToString(),0)])).ToArray();
        using var c=new FlowCanvas(new(blocks));
        var view=new CanvasView(new(420,270),new(0,0,1));
        c.Update(view);
        var sink=new Sink();
        var g=new CanvasGestures(c,sink);
        g.Press(60,55);
        g.Move(-440,55);
        c.Update(view);
        Assert.Equal(0,c.VisibleCards);
        Assert.Equal(0,Assert.Single(c.VisibleLinks));
        Assert.Equal(-250,c.Link(0).X);
        Assert.Equal(640,c.Link(0).Right);
        g.Cancel();
        g.Release(-440,55);
        c.Update(view);
        Assert.Equal(1,c.VisibleCards);
        Assert.Equal(250,c.Link(0).X);
        Assert.Equal("0",Assert.Single(sink.Calls));
    }

    [Fact]
    public void InspectorEditInvalidatesPressedResultWithoutClearingQuery()
    {
        string id="old";
        var picked=new List<string>();
        using var metrics=new Lidara.UI.Skia.SkiaReceiver(()=>null);
        using var panels=new CanvasPanels(new(900,600),metrics,[],(group,q)=>[new(id,"Ответ")],
            (mode,key)=>picked.Add(key));
        panels.Open(CanvasPanel.Search);
        panels.Text("Ответ");
        var row=panels.Frame.Nodes.Single(n=>n.Key=="result/old").Bounds;
        panels.Press(row.X+10,row.Y+10);
        id="new";
        panels.Refresh();
        panels.Root.Input.Release(row.X+10,row.Y+10);
        Assert.Empty(picked);
        Assert.Equal("Ответ",panels.Query);
        panels.Key(UiKey.Enter);
        Assert.Equal("new",Assert.Single(picked));
    }

    [Fact]
    public void WireLossAndRightClickCannotDoubleDelete()
    {
        using var c=new FlowCanvas(Index());
        var sink=new Sink();
        var g=new CanvasGestures(c,sink);
        c.Update(new(new(800,500),new(0,0,1)));
        g.Press(250,146); g.Move(300,178);
        Assert.NotNull(g.Preview);
        g.LostCapture(); g.Release(400,366);
        g.Press(250,146,true); g.LostCapture(); g.Release(250,146,true);
        Assert.Empty(sink.Calls);
        g.Press(250,146); g.Release(400,366);
        g.Press(250,146); g.Release(250,146);
        Assert.NotNull(g.Pending);
        g.Press(400,146); g.Release(400,146);
        g.Press(250,146,true); g.Release(250,146,true); g.Release(250,146,true);
        Assert.Equal(["a->c","a->b","remove a"],sink.Calls);
    }

    [Fact]
    public void MinimapFreezesProjectionAndPanningUsesDips()
    {
        using var c=new FlowCanvas(Index());
        var sink=new Sink();
        var g=new CanvasGestures(c,sink);
        var v=new CanvasView(new(1200,900,144),new(-300,-100,1.5));
        c.Update(v);
        g.Press(100,300,true);
        Assert.True(g.MovingCamera);
        g.Release(250,375,true);
        Assert.False(g.MovingCamera);
        Assert.Equal(new UiTransform(-200,-50,1.5),sink.View);
        UiRect area=new(660,500,126,88);
        g.UpdateMap(area);
        var first=g.Map!.Value;
        g.Press(700*1.5,535*1.5);
        Assert.True(g.MovingCamera);
        g.Move(10000,10000);
        c.Update(v with {Camera=sink.View}); g.UpdateMap(area);
        Assert.Equal(first,g.Map);
        Assert.Equal(400-(first.World.X+first.World.Width)*1.5,sink.View.X,6);
        g.Release(10000,10000);
        Assert.False(g.MovingCamera);
        g.UpdateMap(area);
        Assert.NotEqual(first,g.Map);
    }

    [Theory]
    [InlineData(1301,769,144,3)]
    [InlineData(1901,1144,144,4)]
    public void PanelsUseCurrentPageAndTrapInput(int w,int h,int dpi,int columns)
    {
        var picked=new List<string>();
        var groups=Enumerable.Range(0,20).Select(i=>new CanvasEntry("g"+i,"Категория "+i)).ToArray();
        using var metrics=new Lidara.UI.Skia.SkiaReceiver(()=>null);
        using var panels=new CanvasPanels(new(w,h,dpi),metrics,groups,(group,q)=>Enumerable.Range(0,60)
            .Select(i=>new CanvasEntry("item"+i,"Строка "+i)).Where(e=>e.Title.Contains(q)).ToArray(),
            (mode,key)=>picked.Add(key));
        void Click(string key)
        {
            var n=panels.Frame.Nodes.Single(n=>n.Key==key);
            Assert.True(panels.Press(n.Bounds.X+4,n.Bounds.Y+4));
            panels.Root.Input.Release(n.Bounds.X+4,n.Bounds.Y+4);
        }
        Click("library");
        Assert.Equal(columns,panels.Columns);
        Assert.All(panels.Frame.Nodes,n=>
        {
            Assert.Equal(n.Bounds.Width,n.Visible.Width,6);
            Assert.Equal(n.Bounds.Height,n.Visible.Height,6);
        });
        Click("down"); Click("group/g1"); Click("next");
        Assert.DoesNotContain(panels.Frame.Nodes,n=>n.Key=="result/item0");
        panels.Text("Строка 35");
        Click("result/item35");
        Assert.Equal(CanvasPanel.None,panels.Panel);
        Click("search");
        panels.Text("Строка 4");
        panels.Key(UiKey.Down); panels.Key(UiKey.Enter);
        Assert.Equal(["item35","item40"],picked);
        Click("library"); panels.Text("👋"); panels.Key(UiKey.Backspace);
        Assert.Empty(panels.Query);
        panels.Key(UiKey.Escape);
        Assert.Equal(CanvasPanel.None,panels.Panel);
    }
}
