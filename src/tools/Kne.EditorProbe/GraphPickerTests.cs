// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using KNE.Editor.UI;
using Lidara.UI.Core;
using Lidara.UI.Skia;
using Xunit;

namespace Kne.EditorProbe;

public sealed class GraphPickerTests
{
    [Theory]
    [InlineData(0,"#FF0000")]
    [InlineData(120,"#00FF00")]
    [InlineData(240,"#0000FF")]
    [InlineData(360,"#FF0000")]
    public void HueSurvivesGreyscale(int hue,string hex)
    {
        var p=new SpeakerPalette(null,false,_=>{});
        p.Set(hue,1,1);
        Assert.Equal(hex,p.Result);
        p.Channels[0]=new("#808080");
        p.Edit(0);
        Assert.Equal(hue,p.Hue);
        Assert.Equal(0,p.Saturation);
        p.Set(p.Hue,1,1);
        Assert.Equal(hex,p.Result);
    }

    [Fact]
    public void InvalidChannelsKeepLastColorAndUserText()
    {
        var p=new SpeakerPalette("rgb(34, 85, 136)",null,_=>{});
        Assert.Equal("rgb(34, 85, 136)",p.Result);
        p.Channels[1]=new("256");
        p.Edit(1);
        Assert.NotNull(p.Error);
        Assert.Equal("256",p.Channels[1].Value);
        Assert.Equal(0xff225588u,p.Color);
        p.Channels[1]=new("255");
        p.Edit(1);
        Assert.Null(p.Error);
        Assert.Equal("#FF5588",p.Channels[0].Value);
        p.Channels[0]=new("#123");
        p.Edit(0);
        Assert.NotNull(p.Error);
        Assert.Equal("rgb(255, 85, 136)",p.Result);
    }

    [Theory]
    [InlineData(1100,700)]
    [InlineData(1500,950)]
    public void ProfileListScrollsAndCancellationDoesNotApply(int width,int height)
    {
        using var metrics=new SkiaReceiver(()=>null);
        using var panel=new BrowserPanel(new(),metrics,_=>{});
        panel.Resize(new(width,height,96));
        panel.Mount(new(false,"Проект",[],[new("doc","main.knegraph")]));
        var names=Enumerable.Range(0,40).Select(i=>"Профиль "+i).ToArray();
        int picked=-1;
        panel.OpenCharacters(names,38,i=>picked=i);
        panel.Key(UiKey.Down);
        Assert.Equal("picker-row-39",panel.Focused);
        Assert.True(panel.PickerBox.X>=0 && panel.PickerBox.X+panel.PickerBox.Width<=width);
        Assert.True(panel.PickerBox.Y>=0 && panel.PickerBox.Y+panel.PickerBox.Height<=height);
        panel.Key(UiKey.Escape);
        Assert.False(panel.Picking);
        Assert.Equal(-1,picked);
        panel.OpenCharacters(names,0,i=>picked=i);
        panel.Key(UiKey.Down);
        panel.Focus("picker-apply");
        panel.Key(UiKey.Enter);
        Assert.Equal(1,picked);
        Assert.False(panel.Picking);
    }

    [Fact]
    public void TabRevealsOffscreenControlsButYieldsAtBothEnds()
    {
        using var metrics=new SkiaReceiver(()=>null);
        using var panel=new InspectorPanel(metrics,(_,_)=>{},_=>{},(_,_)=>{});
        panel.Resize(new(1100,700,96),false);
        panel.Set(1,Enumerable.Range(0,30).Select(i=>new InspectorField("id"+i,InspectorKind.Edit,"Имя "+i)),"id0");
        Assert.False(panel.Navigate(UiKey.Tab,true,false,null));
        for (int i=1;i<30;i++)
        {
            Assert.True(panel.Navigate(UiKey.Tab,false,false,null));
            Assert.Equal("id"+i,panel.Focused);
            Assert.False(panel.Frame.Nodes.Single(n=>n.Key==panel.Focused).Visible.IsEmpty);
        }
        Assert.False(panel.Navigate(UiKey.Tab,false,false,null));
    }
}
