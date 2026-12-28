// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed class HotkeySheet(HotkeyDraft draft,FormColors colors,Action<string> command) : FormSheet
{
    internal override FormColors Colors => colors;
    internal override string Title => "Горячие клавиши";
    internal HotkeyDraft Draft => draft;
    private readonly TextValue search = new("filter","Поиск по действиям во всех категориях","");
    private int first,page;
    internal string? Error { get; set; }
    private const int Left = 189;

    internal override void Draw(FormSurface s,double width,double height)
    {
        double w = width-Left-18;
        double footer = height-56;
        double capture = footer-(w < 545 ? 136 : 104);
        double pitch = w < 545 ? 46 : 34;
        page = Math.Max(1,(int)((capture-64)/pitch));
        first = Math.Clamp(first,0,Math.Max(0,draft.Visible.Length-page));
        for (int i=0;i<draft.Categories.Length;i++)
        {
            int index = i;
            s.Button("category/"+index,new(18,18+i*36,155,35),draft.Categories[i],selected:index == draft.Category,
                command:() => { first = 0; draft.Filter(index,search.Text); Error = null; },role:"row");
        }
        s.Icon("magnifier",new(Left,25,20,20),"search",colors.Text);
        s.Field(search,new(Left+26,18,w-26,34));
        s.Group("bindings",new(Left,62,w,capture-62),() =>
        {
            for (int i=first;i<Math.Min(first+page,draft.Visible.Length);i++)
            {
                var item = draft.Visible[i];
                string label = draft.Keys(item);
                double y = (i-first)*pitch;
                s.Button("bind/"+item.Id,new(0,y,w-8,pitch-1),"",selected:draft.Recording == item,
                    name:item.Title+" · "+label,role:"row",command:() => { Error = null; draft.Record(item); });
                double span = Math.Min(w*.42,s.Measure(label)+12);
                s.Label("name/"+item.Id,new(6,y+5,w-span-32,pitch-6),item.Title,wrap:true);
                s.Label("keys/"+item.Id,new(w-12-span,y+5,span,pitch-6),label,wrap:true);
            }
            if (draft.Visible.Length > page)
                s.Box("scrollbar",new(w-6,first*(capture-62)/draft.Visible.Length,5,
                    page*(capture-62)/draft.Visible.Length),colors.Muted);
        },new(first,page,draft.Visible.Length),"Действия");
        s.Label("capture",new(Left,capture,w,52),Error ?? draft.Status,wrap:true,status:true);
        double top = capture+53;
        s.Button("confirm",new(Left,top,201,34),"Подтвердить сочетание",draft.Pending != null);
        s.Button("discard",new(Left+209,top,151,34),"Отменить запись");
        s.Button("unbind",new(w<545 ? Left : Left+368,w<545 ? top+37 : top,168,34),"Убрать сочетание");
        s.Button("export",new(18,footer,140,36),"Экспорт JSON…");
        s.Button("import",new(166,footer,140,36),"Импорт JSON…");
        s.Button("accept",new(314,footer,112,36),"Сохранить");
        s.Button("reject",new(434,footer,96,36),"Отмена");
    }

    internal override void Changed(string key)
    {
        first = 0;
        Error = null;
        draft.Filter(draft.Category,search.Text);
    }

    internal override void Invoke(string action)
    {
        Error = null;
        switch (action)
        {
            case "confirm":
                draft.Confirm();
                // A conflict keeps recording alive. Return focus to the row
                // so the next chord can immediately replace the rejected one.
                if (draft.Recording is {} item) NextFocus = "bind/"+item.Id;
                break;
            case "discard": draft.Cancel(); break;
            case "unbind": draft.Confirm(clear:true); break;
            default: command(action); break;
        }
    }

    internal override void Scroll(string key,int offset) => first = offset;
    internal override bool Wheel(double x,double y,int steps)
    {
        if (x >= Left) first -= steps*3;
        return true;
    }

    internal override bool Key(string? focused,UiKey key,bool shift)
    {
        if (key == UiKey.Escape)
        {
            if (draft.Recording != null) draft.Cancel();
            else Invoke("reject");
            return true;
        }
        if (focused?.StartsWith("bind/") != true || draft.Visible.Length == 0) return false;
        int i = Array.FindIndex(draft.Visible,a => "bind/"+a.Id == focused);
        int next = key switch
        {
            UiKey.Down => i+1,UiKey.Up => i-1,UiKey.Home => 0,UiKey.End => draft.Visible.Length-1,
            UiKey.PageDown => i+page,UiKey.PageUp => i-page,_ => i
        };
        if (next == i) return false;
        next = Math.Clamp(next,0,draft.Visible.Length-1);
        first = Math.Clamp(first,next-page+1,next);
        NextFocus = "bind/"+draft.Visible[next].Id;
        return true;
    }
}
