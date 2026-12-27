// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Editor.UI;
using Lidara.UI.Core;
using Xunit;

namespace Kne.EditorProbe;

public sealed class ShaderPanelTests
{
    [Theory]
    [InlineData(700,500,96)]
    [InlineData(700,500,144)]
    [InlineData(980,680,192)]
    public void ScrollRevealsKeyboardFocusAndPressHasOneOwner(int w,int h,int dpi)
    {
        int choose=0,navigate=0;
        var changes=new List<(int,double)>();
        using var panel=new ShaderPanel(new(w*dpi/96,h*dpi/96,dpi),()=>choose++,()=>navigate++,
            (i,v)=>changes.Add((i,v)));
        panel.Set(Enumerable.Range(0,20).Select(i=>new ShaderField("Цвет "+i,0,1,.5)).ToArray(),"file",false);
        panel.Key(UiKey.Space);
        Assert.Equal(1,choose);
        for (int i=0;i<20;i++)
        {
            panel.Key(UiKey.Tab);
            var n=panel.Frame.Nodes.Single(n=>n.Id==panel.Root.Input.Focused);
            Assert.Equal("field/"+i,n.Key);
            Assert.Equal("slider",n.Semantics.Role);
            Assert.Equal(n.Bounds,n.Visible);
            Assert.Equal(260*dpi/96d,n.Bounds.Width,5);
            Assert.True(n.Bounds.X>(panel.Picture.X+panel.Picture.Width)*dpi/96);
        }
        panel.Key(UiKey.End);
        Assert.Equal((19,1d),Assert.Single(changes));
        panel.Wheel(30);
        var field=panel.Frame.Nodes.Single(n=>n.Key=="field/0");
        panel.Press(field.Bounds.X+1,field.Bounds.Y+5);
        panel.Cancel();
        panel.Release(field.Bounds.X+field.Bounds.Width,field.Bounds.Y+5);
        Assert.Equal((0,0d),changes.Last());
        panel.Set([],"Invert · цикл значений",true);
        panel.Key(UiKey.Enter);
        Assert.Equal(1,navigate);
        panel.Key(UiKey.Tab,true);
        panel.Key(UiKey.Enter);
        Assert.Equal(2,choose);
        panel.Set([],"Нет Fragment Output",false);
        Assert.False(panel.Frame.Nodes.Single(n=>n.Key=="status").HitTest);
    }
}
