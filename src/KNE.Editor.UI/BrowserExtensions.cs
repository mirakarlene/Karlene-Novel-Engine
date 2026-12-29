// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed record ExtensionRow(string Id,string Text,string Role="button",bool Enabled=true)
{
    internal string Key => "extension/"+Id;
}

internal sealed class ExtensionPage(string id,string title,ExtensionRow[] rows,UiElement? component=null)
{
    internal string Id => id;
    internal string Title => title;
    internal ExtensionRow[] Rows => rows;
    internal UiElement? Component => component;
    internal int First { get; set; }
    internal Dictionary<string,UiEditor> Fields { get; } = rows.Where(r => r.Role=="edit")
        .ToDictionary(r => r.Key,r => new UiEditor(r.Text,singleLine:true));
}

internal sealed partial class BrowserPanel
{
    internal bool ExtensionsEnabled { get; set; }
    internal ExtensionPage? Extension { get; private set; }
    private int extensionPage;

    // Keys are local to the component. Never interpret a plugin's "file.new"
    // as a shell action, even if its own OnInvoke returns false.
    private bool InComponent(long id)
    {
        if (Extension?.Component == null || id==0 || Frame.Nodes == null) return false;
        var source=Frame.Nodes.FirstOrDefault(n => n.Id==id);
        if (source.Id==0) return false;
        int parent=source.Parent;
        while (parent>=0)
        {
            var node = Frame.Nodes[parent];
            if (node.Key=="extension-content") return true;
            parent=node.Parent;
        }
        return false;
    }

    internal void PresentExtension(ExtensionPage page)
    {
        Cancel();
        menu=null;
        Code=null; Debug=null;
        ShowingAnalysis=false;
        Scenes=null;
        Extension=page;
        firstTab=Math.Max(0,Array.FindIndex(shell!.Tabs,t => t.Id==page.Id));
        Layout();
        if (page.Component==null) Focus("extension-list");
    }

    private void ExtensionBody(ExtensionPage page,UiRect area)
    {
        if (page.Component is {} content)
        {
            parts.Add(Node("extension-content",area,role:"group",name:page.Title,children:[content]));
            return;
        }
        const int stride=44;
        extensionPage=Math.Max(1,(int)(area.Height/stride));
        page.First=Offset(page.First,extensionPage,page.Rows.Length,-1);
        var rows=new List<UiElement>();
        for(int i=page.First;i<Math.Min(page.Rows.Length,page.First+extensionPage);i++)
        {
            var row=page.Rows[i];
            page.Fields.TryGetValue(row.Key,out var field);
            rows.Add(Node(row.Key,new(8,(i-page.First)*stride+2,area.Width-28,38),
                field==null ? Fit(row.Text,area.Width-50) : "",row.Role,
                row.Role=="button" ? () => Command!("extension",row.Id) : null,
                row.Role=="text" ? null : Surface,row.Role=="text" ? null : 0xff686079,
                name:field==null ? row.Text : row.Id,color:row.Enabled ? Foreground : Muted,
                padding:8,field:field,disabled:!row.Enabled));
        }
        AddList("extension-list",page.Title,area,rows,page.First,extensionPage,page.Rows.Length);
    }

    // Only the visible slice is mounted. Move focus through the logical
    // list so that keyboard navigation can reach rows outside the viewport.
    private bool MoveExtension(string? active,UiKey key,bool shift)
    {
        var page=Extension!;
        if (page.Component!=null || active==null) return false;
        int current=Array.FindIndex(page.Rows,r => r.Key==active);
        if (current<0 && active!="extension-list") return false;
        int delta=key switch
        {
            UiKey.Tab => shift ? -1 : 1, UiKey.Down => 1, UiKey.Up => -1,
            UiKey.PageDown => extensionPage, UiKey.PageUp => -extensionPage, _ => 0
        };
        if (delta==0 || current<0 && delta<0 || page.Rows.Length==0) return false;
        int next=current<0 ? page.First : current+delta;
        if (Math.Abs(delta)>1) next=Math.Clamp(next,0,page.Rows.Length-1);
        for (;next>=0 && next<page.Rows.Length;next+=Math.Sign(delta))
        {
            var row=page.Rows[next];
            if (!row.Enabled || row.Role=="text") continue;
            page.First=Offset(page.First,extensionPage,page.Rows.Length,next);
            Layout();
            Focus(row.Key);
            return true;
        }
        return false;
    }
}
