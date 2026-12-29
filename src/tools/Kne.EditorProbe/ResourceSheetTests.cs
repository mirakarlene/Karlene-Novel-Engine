// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using KNE.Editor.UI;
using Lidara.UI.Core;
using Lidara.UI.Skia;
using Xunit;

namespace Kne.EditorProbe;

public sealed class ResourceSheetTests
{
    private static readonly FormColors Colors=new(0xff171322,0xff241e32,0xffffffff,0xff686079,0xffc7bed7,0xff453658,0xfff49a47);

    [Theory]
    [InlineData(640,420,96)]
    [InlineData(640,420,144)]
    [InlineData(820,540,96)]
    [InlineData(820,540,144)]
    public void VirtualRowsKeepNamesAndKeyboardNavigation(int width,int height,int dpi)
    {
        using var metrics=new SkiaReceiver(()=>null);
        using var panel=new BrowserPanel(new(),metrics,_=>{});
        string? command=null;
        var sheet=new ResourceSheet("Выберите ресурс","Проект",[],Colors){Send=s=>command=s};
        var items=Enumerable.Range(0,10000).Select(i=>new ResourceItem(
            "Файл с очень длинным названием в каталоге проекта "+i+".png",false)).ToArray();
        sheet.Present(new("Проект",null,items));
        panel.Resize(new(width*dpi/96,height*dpi/96,dpi),sheet);
        Assert.Equal("resource/1/0",panel.Focused);
        Assert.True(panel.Frame.Nodes.Single(n=>n.Key=="up").Semantics.Disabled);
        Assert.DoesNotContain(panel.Frame.Nodes,n=>n.Key.StartsWith("drive/"));
        Assert.InRange(panel.Frame.Nodes.Count(n=>n.Key.StartsWith("resource/")),6,11);
        foreach (var n in panel.Frame.Nodes.Where(n=>n.Semantics.Action!=null))
        {
            Assert.False(n.Visible.IsEmpty);
            Assert.Equal(n.Bounds,n.Visible);
        }
        panel.Key(UiKey.End);
        Assert.Equal("resource/1/9999",panel.Focused);
        Assert.Equal(items[^1].Name,sheet.Name.Text);
        Assert.Contains(items[^1].Name,panel.Frame.Nodes.Single(n=>n.Key==panel.Focused).Semantics.Name);
        panel.Key(UiKey.PageUp);
        Assert.NotEqual(items[^1].Name,sheet.Name.Text);
        panel.Key(UiKey.Home);
        panel.Key(UiKey.Down);
        panel.Key(UiKey.Enter);
        Assert.Equal("open",command);
        Assert.Equal(items[1].Name,sheet.Requested);
        panel.Key(UiKey.Tab);
        Assert.Equal("name",panel.Focused);
        panel.Key(UiKey.Tab,shift:true);
        Assert.Equal("resource/1/1",panel.Focused);
        panel.Key(UiKey.Escape);
        Assert.Equal("cancel",command);
    }

    [Fact]
    public void FolderChangeInvalidatesOldRowsAndAllowsReturningToProject()
    {
        using var metrics=new SkiaReceiver(()=>null);
        using var panel=new BrowserPanel(new(),metrics,_=>{});
        string? command=null;
        var sheet=new ResourceSheet("Загрузить текстуру","Проект",["Диск"],Colors){Send=s=>command=s};
        sheet.Present(new("Проект","Диск",[new("Сцены",true)]));
        panel.Resize(new(640,420,96),sheet);
        var row=panel.Frame.Nodes.Single(n=>n.Key==panel.Focused);
        panel.Press(row.Bounds.X+12,row.Bounds.Y+12);
        panel.Release(row.Bounds.X+12,row.Bounds.Y+12,true);
        Assert.Equal("open",command);
        Assert.Equal("Сцены",sheet.Requested);
        sheet.Present(new("Сцены","Проект",[new("фон.png",false)]));
        panel.Layout();
        Assert.DoesNotContain(panel.Frame.Nodes,n=>n.Id==row.Id);
        Assert.Empty(sheet.Name.Text);
        panel.Key(UiKey.Backspace);
        Assert.Equal("navigate",command);
        Assert.Equal("Проект",sheet.Requested);
        panel.Focus("drive/0");
        panel.Key(UiKey.Enter);
        Assert.Equal("Диск",sheet.Requested);
        sheet.Present(new("Диск",null,[]));
        panel.Layout();
        Assert.Equal("name",panel.Focused);
        panel.Focus("project");
        panel.Key(UiKey.Space);
        Assert.Equal("Проект",sheet.Requested);
    }

    [Fact]
    public void EnterUsesEditedPathAndCancelIsAvailableWhileReading()
    {
        using var metrics=new SkiaReceiver(()=>null);
        using var panel=new BrowserPanel(new(),metrics,_=>{});
        string? command=null;
        var sheet=new ResourceSheet("Выбрать ресурс","Проект",[],Colors){Send=s=>command=s};
        sheet.Present(new("Проект",null,[]));
        panel.Resize(new(640,420,96),sheet);
        sheet.Location.Replace("game");
        panel.Layout();
        panel.Focus("location");
        panel.Key(UiKey.Enter);
        Assert.Equal("navigate",command);
        Assert.Equal("game",sheet.Requested);
        sheet.Loading=true;
        panel.Layout();
        Assert.True(panel.Frame.Nodes.Single(n=>n.Key=="open").Semantics.Disabled);
        panel.Key(UiKey.Escape);
        Assert.Equal("cancel",command);
    }
}
