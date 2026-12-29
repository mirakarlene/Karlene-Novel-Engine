// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using KNE.Editor.UI;
using Lidara.UI.Core;
using Lidara.UI.Skia;
using Xunit;

namespace Kne.EditorProbe;

public sealed class InspectorTableTests
{
    [Fact]
    public void TemplatePickerRevealsItsFirstOptionAtTheBottom()
    {
        using var metrics=new SkiaReceiver(()=>null);
        int selected=-1;
        using var panel=new InspectorPanel(metrics,(_,index)=>selected=int.Parse(index),_=>{},(_,_)=>{});
        panel.Resize(new(1100,480,96),false);
        var fields=Enumerable.Range(0,20).Select(i=>new InspectorField("before"+i,InspectorKind.Edit,"Поле")).ToList();
        fields.Add(new("templates",InspectorKind.Select,"Формулы проекта",Options:[
            "Бонус · открытая схема · очень длинное имя блока", "Очки · main.knegraph · второй блок"]));
        panel.Set(1,fields,"templates");
        panel.Key(UiKey.Enter);
        var option=panel.Frame.Nodes.Single(n=>n.Key=="option/0/templates");
        Assert.Equal("select",option.Semantics.Action);
        Assert.Equal(option.Bounds,option.Visible);
        Assert.True(panel.Navigate(UiKey.Tab,false,false,null));
        panel.Key(UiKey.Enter);
        Assert.Equal(0,selected);
        Assert.Equal("templates",panel.Focused);
    }

    [Theory]
    [InlineData(1100,700,96,100)]
    [InlineData(1100,700,144,64)]
    [InlineData(1500,950,96,64)]
    [InlineData(1500,950,144,100)]
    public void FullTableScrollsInsideInspectorAndTabReachesEveryCell(int w,int h,int dpi,int count)
    {
        using var metrics=new SkiaReceiver(()=>null);
        using var panel=new InspectorPanel(metrics,(_,_)=>{},_=>{},(_,_)=>{});
        panel.Resize(new(w*dpi/96,h*dpi/96,dpi),false);
        var items=new List<InspectorField>
        {
            new("before",InspectorKind.Edit,"Название"),
            new("left",InspectorKind.Caption,"Имя",Column:0),
            new("right",InspectorKind.Caption,"Выражение",Column:1)
        };
        for (int i=0;i<2*count;i++)
            items.Add(new("cell"+i,InspectorKind.Edit,"Строка "+i,i.ToString(),Column:i%2));
        items.Add(new("plus",InspectorKind.Button,"+ Строка",Column:0));
        items.Add(new("minus",InspectorKind.Button,"− Строка",Column:1));
        panel.Set(1,items,"before");
        var header=panel.Frame.Nodes.Single(n=>n.Key=="left").Bounds;
        var plus=panel.Frame.Nodes.Single(n=>n.Key=="plus").Bounds;
        var minus=panel.Frame.Nodes.Single(n=>n.Key=="minus").Bounds;
        Assert.True(plus.Y-header.Y<=240*dpi/96d);
        Assert.True(plus.X+plus.Width<=minus.X);
        var first=panel.Frame.Nodes.Single(n=>n.Key=="cell0").Bounds;
        panel.Wheel(-2,first.Y*96/dpi+10);
        Assert.DoesNotContain(panel.Frame.Nodes,n=>n.Key=="cell0");
        Assert.Equal(plus,panel.Frame.Nodes.Single(n=>n.Key=="plus").Bounds);
        Assert.Equal(first,panel.Frame.Nodes.Single(n=>n.Key=="cell4").Bounds);
        for (int i=0;i<count*2;i++)
        {
            Assert.True(panel.Navigate(UiKey.Tab,false,false,null));
            Assert.Equal("cell"+i,panel.Focused);
            Assert.Equal(i/2,panel.TableRow);
            var active=panel.Frame.Nodes.Single(n=>n.Key==panel.Focused);
            Assert.Equal(active.Bounds,active.Visible);
        }
        Assert.True(panel.Navigate(UiKey.Tab,false,false,null));
        Assert.Equal("plus",panel.Focused);
        Assert.True(panel.Navigate(UiKey.Tab,true,false,null));
        Assert.Equal("cell"+(count*2-1),panel.Focused);
        panel.Set(2,items.Take(5),"cell0");
        Assert.Equal(0,panel.TableRow);
    }
}
