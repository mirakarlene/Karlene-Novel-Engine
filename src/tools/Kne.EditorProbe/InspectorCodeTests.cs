// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using KNE.Editor.UI;
using Lidara.UI.Core;
using Lidara.UI.Skia;
using Xunit;

namespace Kne.EditorProbe;

public sealed class InspectorCodeTests
{
    [Theory]
    [InlineData(1100,700,96)]
    [InlineData(1100,700,144)]
    [InlineData(1500,950,96)]
    [InlineData(1500,950,144)]
    public void LuaFieldsScrollWithinTheirClipAndKeepTheNextControlVisible(int width,int height,int dpi)
    {
        using var metrics=new SkiaReceiver(()=>null);
        using var panel=new InspectorPanel(metrics,(_,_)=>{},_=>{},(_,_)=>{});
        double scale=dpi/96d;
        panel.Resize(new(width*dpi/96,height*dpi/96,dpi),false);
        var code=string.Join("\n",Enumerable.Repeat("print(123)",80));
        panel.Set(1,[
            new("luaCode",InspectorKind.Edit,"Исходный код",code,Multiline:true,Code:true),
            new("luaClose",InspectorKind.Edit,"Закрытие тела","end",Multiline:true,Code:true),
            new("externalLua",InspectorKind.Button,"Открыть исходник во внешнем редакторе")
        ],"luaCode");
        var first=panel.Frame.Nodes.Single(n=>n.Key=="luaCode");
        var next=panel.Frame.Nodes.Single(n=>n.Key=="luaClose");
        Assert.Equal(200*scale,first.Visible.Height,2);
        Assert.Equal(72*scale,next.Visible.Height,2);
        Assert.True(first.Visible.Y+first.Visible.Height<=next.Visible.Y);
        Assert.Contains(panel.Frame.Commands,d=>d.Monospace && d.Kind==UiPrimitive.Text);
        panel.Wheel(first.Bounds.Y<first.Visible.Y ? 1 : -1,40);
        var moved=panel.Frame.Nodes.Single(n=>n.Key=="luaCode");
        Assert.NotEqual(first.Bounds.Y,moved.Bounds.Y);
        Assert.Equal(first.Visible,moved.Visible);
        Assert.Equal(next.Bounds,panel.Frame.Nodes.Single(n=>n.Key=="luaClose").Bounds);
        Assert.True(panel.Navigate(UiKey.Tab,false,false,null));
        Assert.Equal("luaClose",panel.Focused);
        Assert.True(panel.Navigate(UiKey.Tab,true,false,null));
        Assert.Equal("luaCode",panel.Focused);
    }

    [Fact]
    public void EditableSuggestionsReturnTheSelectedTextAndRestoreEditorFocus()
    {
        using var metrics=new SkiaReceiver(()=>null);
        string? value=null;
        using var panel=new InspectorPanel(metrics,(_,v)=>value=v,_=>{},(_,_)=>{});
        panel.Resize(new(1100,480,96),false);
        panel.Set(1,[new("position",InspectorKind.Edit,"Положение","custom",Options:["left","center"])],"position");
        panel.Key(UiKey.Tab);
        Assert.Equal("suggest/position",panel.Focused);
        panel.Key(UiKey.Enter);
        panel.Key(UiKey.Tab);
        panel.Key(UiKey.Down);
        panel.Key(UiKey.Enter);
        Assert.Equal("center",value);
        Assert.Equal("position",panel.Focused);
        Assert.DoesNotContain(panel.Frame.Nodes,n=>n.Key.StartsWith("option/"));
    }
}
