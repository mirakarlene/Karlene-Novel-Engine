// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using KNE.Graphics.Abstractions;
using KNE.Rendering;
using Lidara.UI.Core;

namespace KNE.Player.UI;

public sealed record GameField(string Id,string Role,string Text,bool Enabled);

public sealed class GameExtensionView(string title,GameField[] fields,UiElement? component=null)
{
    internal string Title => title;
    internal GameField[] Fields => fields;
    internal UiElement? Component => component;
    internal Dictionary<string,UiEditor> Editors { get; } = fields.Where(f => f.Role=="edit")
        .ToDictionary(f => f.Id, f => new UiEditor(f.Text,singleLine:true));
    public Dictionary<string,string> Values() => Editors.ToDictionary(e => e.Key,e => e.Value.Value);
}

public sealed partial class LidaraPage
{
    private GameExtensionView? extension;
    private const int Rows = 8;
    private string? nextField;

    // The modal owns a separate input scope. Repainting after a resize
    // must not replace the field editors or invalidate pending UIA focus.
    public ImmutableArray<Draw> BuildExtension(GameExtensionView view, SceneTheme theme)
    {
        bool opening=extension!=view;
        extension=view;
        if (opening)
        {
            first=0;
            screen=null;
            editor=null;
            sliders.Clear();
            images.Clear();
        }
        accepted=null;
        invoked=null;
        verbs.Clear();
        var children=new List<UiElement>();
        if (view.Component!=null) children.Add(view.Component);
        else
        {
            children.Add(Node("panel",new(new(Width:720,Height:604),new(280,58),Fill:theme.Panel,Outline:theme.Border)));
            children.Add(Node("title",new(new(Width:664,Height:52),new(308,82),
                new("text",view.Title),Text:new(view.Title,26,theme.Foreground,true))));
            var rows=new List<UiElement>();
            first=Math.Clamp(first,0,Math.Max(0,view.Fields.Length-Rows));
            for(int i=first;i<Math.Min(view.Fields.Length,first+Rows);i++)
            {
                var field=view.Fields[i];
                view.Editors.TryGetValue(field.Id,out var edit);
                bool button=field.Role=="button";
                var action=button ? "invoke" : edit!=null ? "setValue" : null;
                string label=edit==null ? field.Text : field.Id;
                rows.Add(Node("field/"+field.Id,new(new(Width:652,Height:46,Padding:9),new(0,(i-first)*54),
                    new(field.Role,label,Disabled:!field.Enabled,Action:action),HitTest:field.Enabled && action!=null,
                    Fill:action!=null ? theme.Button : null,Outline:action!=null ? theme.Border : null,
                    Text:new(edit==null ? field.Text : "",20,field.Enabled ? theme.Foreground : theme.Border),
                    Editor:edit,FocusColor:theme.Name)));
            }
            UiVisual list=new(new(Width:664,Height:432),new(308,138),
                new("list",view.Title,Action:"scroll",Scroll:new(first,Rows,view.Fields.Length)),HitTest:true);
            children.Add(UiElement.Create<ScrollArea,(UiVisual,Action<int>)>("fields",(list,n => first=n),rows.ToArray()));
            if (view.Fields.Length>Rows)
                children.Add(Node("thumb",new(new(Width:6,Height:432d*Rows/view.Fields.Length),
                    new(966,138+432d*first/view.Fields.Length),Fill:theme.Border)));
            children.Add(Node("back",new(new(Width:660,Height:48,Padding:10),new(308,586),
                new("button","Назад",Action:"invoke"),HitTest:true,Fill:theme.Button,Outline:theme.Border,
                Text:new("Назад",20,theme.Foreground),FocusColor:theme.Name)));
        }
        var tree=Node("extension",new(new(Width:1280,Height:720),Semantics:new("dialog",view.Title,Modal:true),
            Fill:0xaa160d24),children.ToArray());
        if (opening) root.ReplaceDocument(tree);
        else root.SetContent(tree);
        root.TryPresent();
        if (view.Component==null)
        {
            foreach(var n in Frame.Nodes)
            {
                if (n.Semantics.Role=="button" && !n.Semantics.Disabled) verbs.Add(n.Id,n.Key);
                if (n.Key==nextField) root.Input.Focus(n.Id);
            }
            if (opening) root.Input.Key(UiKey.Tab);
        }
        nextField=null;
        root.TryPresent();
        return pending=drawing.Translate("shell:extension");
    }

    // Traverse the full logical list, including controls outside the current
    // slice. Text-only rows can also be inspected with PageUp and PageDown.
    private bool NavigateExtension(UiKey key,bool shift)
    {
        if (extension is not { Component:null } view) return false;
        if (key is UiKey.PageDown or UiKey.PageUp)
        {
            first=Math.Clamp(first+(key==UiKey.PageDown ? Rows : -Rows),0,Math.Max(0,view.Fields.Length-Rows));
            return true;
        }
        if (key!=UiKey.Tab) return false;
        string? active=Frame.Nodes.FirstOrDefault(n=>n.Id==Focus).Key;
        int nFields=view.Fields.Length;
        int index=Array.FindIndex(view.Fields,f=>"field/"+f.Id==active);
        for (int step=0;step<=nFields;step++)
        {
            index=(index+(shift ? nFields : 1))%(nFields+1);
            if (index==nFields) { nextField="back"; break; }
            var item=view.Fields[index];
            if (!item.Enabled || item.Role=="text") continue;
            nextField="field/"+item.Id;
            first=Math.Clamp(first,index-Rows+1,index);
            break;
        }
        return true;
    }

    public void DetachExtension()
    {
        if (extension==null) return;
        accepted=null;
        extension=null;
        nextField=null;
        verbs.Clear();
        root.ReplaceDocument(null);
    }
}
