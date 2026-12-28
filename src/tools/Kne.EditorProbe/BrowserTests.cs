// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Editor.UI;
using Xunit;

namespace Kne.EditorProbe;

public sealed class BrowserTests
{
    private static BrowserItem Folder(string name) => new(name,name,"","Папка",true,0);
    private static BrowserItem File(string folder,string name) =>
        new(Path.Combine(folder,name),name,folder,"Документ",false,1);

    [Fact]
    public void FilterPreservesAncestorsAndSelectionAcrossReorderAndRefresh()
    {
        var owner = new object();
        var model = new BrowserModel();
        var item = File("папка","ответ.txt");
        BrowserItem[] snapshot = [Folder("папка"),item,File("папка","ещё.txt"),Folder("пусто")];
        model.Bind(owner,"root",snapshot);
        model.Navigate("папка",item.Path);
        model.Order(BrowserOrder.Name);
        model.Order(BrowserOrder.Name);
        model.Filter("ПАПКА/ответ");
        Assert.Equal(item,Assert.Single(model.Files));
        Assert.Equal(new[]{snapshot[0],item},model.Tree);
        model.Filter("пусто");
        Assert.Empty(model.Files);
        Assert.Equal(item.Path,model.Selected);
        model.Filter("");
        model.Bind(owner,"root",snapshot.ToArray());
        Assert.Equal(item.Path,model.Selected);
        Assert.Equal(4,model.Tree.Length);
        model.Bind(owner,"root",[Folder("пусто")]);
        Assert.Empty(model.Selected);
        Assert.Empty(model.Folder);
    }

    [Fact]
    public void ReturningToSamePathCannotReviveAnOldCommand()
    {
        var owner = new object();
        var model = new BrowserModel();
        BrowserItem[] snapshot = [Folder("one"),File("one","same.txt"),Folder("two"),File("two","same.txt")];
        model.Bind(owner,"root",snapshot);
        model.Navigate("one",snapshot[1].Path);
        var request = model.Request(BrowserVerb.Delete,model.Selected);
        model.Navigate("two",snapshot[3].Path);
        Assert.NotEqual(request.Path,model.Selected);
        model.Navigate("one",snapshot[1].Path);
        Assert.False(model.Current(request));
        var current = model.Request(BrowserVerb.Open,model.Selected);
        // Same root, different owner. Selection and folder state are local
        // to the loaded project instance, including unsaved edits.
        model.Bind(new object(),"root",snapshot);
        Assert.False(model.Current(current));
        Assert.Empty(model.Selected);
        Assert.Empty(model.Folder);
        Assert.Equal(2,model.Tree.Length);
    }
}
