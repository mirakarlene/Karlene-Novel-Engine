// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed record CodeTab(string Id,string Title,CodeView View,bool Lua,bool External,IGraphTab? Graph=null,bool? Convertible=null,bool CanExport=false);

internal sealed partial class BrowserPanel
{
    internal string SaveKeys { get; set; }="Ctrl+S";
    internal string SearchKeys { get; set; }="Tab";
    internal CodeTab? Code { get; private set; }
    internal CodeView? Viewport => Sheet switch
    {
        ScriptReviewSheet review => review.View,
        null => Graph==null ? Code?.View ?? Debug?.Variables : null,
        _ => null
    };
    private string FieldKey => Code!=null ? "code/"+Code.Id : Debug!=null ? "variables" : "code";
    internal bool InCode => Viewport!=null && Focused==FieldKey;
    internal void UpdateCode()
    {
        if (Viewport?.Invalid==true || Viewport!=null && lastCodeFocus!=Focused) Layout();
        lastCodeFocus=Focused;
    }
    private string? lastCodeFocus;

    internal void PresentCode(CodeTab tab)
    {
        bool changed=Code?.View!=tab.View;
        bool refresh=Code!=tab;
        if (changed)
        {
            Cancel();
            Root.Input.ClearFocus();
            Scenes=null;
            ShowingAnalysis=false;
            Testing=null;
            Extension=null;
            Debug=null;
            debugControls=null;
        }
        Code=tab;
        if (refresh) Layout();
        if (changed)
        {
            if (Graph==null) Focus(FieldKey);
            UpdateCode();
        }
    }

    internal bool CodeShortcut(char shortcut,bool f9)
    {
        if (Graph!=null || Code is not {} tab || Running || Root.Input.Composing) return false;
        if (shortcut=='F')
        {
            tab.View.Searching=true;
            Layout();
            Focus("query/"+tab.Id);
            Root.Input.Key(UiKey.SelectAll);
        }
        else if (f9 && InCode && !tab.Lua)
        {
            tab.View.ToggleBreakpoint?.Invoke(tab.View.Row+1);
            Layout();
        }
        else return false;
        return true;
    }

    private bool EditKey(UiKey key,bool shift,IUiClipboard? clipboard)
    {
        if (Viewport is not {} view || Running || menu!=null) return false;
        if (Root.Input.Composing)
        {
            if (key==UiKey.Escape) Root.Input.Compose(null);
            return true;
        }
        if (view.Searching && Code!=null && (Focused=="query/"+Code.Id || InCode))
        {
            if (key==UiKey.Escape)
            {
                view.Searching=false;
                Layout();
                Focus(FieldKey);
                return true;
            }
            if (key==UiKey.Enter && !InCode)
            {
                view.Find(shift);
                Layout();
                return true;
            }
        }
        if (!InCode || key==UiKey.Escape || key==UiKey.Tab && view.ReadOnly) return false;
        Root.Input.Key(key,shift,clipboard:clipboard);
        UpdateCode();
        return true;
    }

    private void CodeBody(CodeTab tab,UiRect area)
    {
        double x=area.X,y=area.Y;
        var view=tab.View;
        var doc=view.Buffer;
        parts.Add(Node("code-title",new(x,y,area.Width,24),Fit(tab.Title,area.Width)));
        y+=30;
        void Tool(string id,string label,bool enabled=true)
        {
            double w=Math.Ceiling(metrics.Measure(label,14).Width)+22;
            if (x+w>area.X+area.Width) { x=area.X; y+=38; }
            parts.Add(Node("code-"+id,new(x,y,w,33),label,"button",()=>
            {
                if (id is "undo" or "redo")
                {
                    if (tab.Graph!=null) tab.Graph.History(id=="redo");
                    else { doc.History(id=="redo"); Layout(); Focus(FieldKey); }
                }
                else Command!("code."+id,tab.Id);
            },Surface,0xff686079,padding:7,disabled:!enabled));
            x+=w+5;
        }
        Tool("save","Сохранить");
        if (tab.Graph!=null && tab.Id.EndsWith(".kneshader",StringComparison.OrdinalIgnoreCase)) Tool("shader","Предпросмотр шейдера");
        if (tab.Graph!=null && tab.Id.EndsWith(".vlua",StringComparison.OrdinalIgnoreCase)) Tool("check","Проверить Lua");
        if (!tab.Lua)
        {
            Tool("preview","Предпросмотр фрейма");
            Tool("test","Тестировать сцену");
            if (AllowTesting) Tool("embed","Встроенный предпросмотр");
        }
        if (tab.External) Tool("external","Внешний редактор");
        if (!tab.Lua)
        {
            Tool("main","Сделать главной");
            Tool("export","Копия как KRL…",tab.CanExport);
        }
        Tool("undo","Отменить",tab.Graph?.CanUndo ?? doc.CanUndo);
        Tool("redo","Повторить",tab.Graph?.CanRedo ?? doc.CanRedo);
        Tool("close","Закрыть");
        y+=43;
        x=area.X;
        var rect=new UiRect(x,y,area.Width,area.Y+area.Height-y-42);
        if (tab.Graph!=null) GraphBody(tab.Graph,rect);
        else parts.Add(view.Build(metrics,FieldKey,"Редактор кода · "+tab.Title,rect,InCode,true,Running));
        if (view.Searching)
        {
            double w=Math.Min(320,rect.Width-94);
            parts.Add(Node("query/"+tab.Id,new(x+rect.Width-w-90,y+4,w,32),role:"edit",fill:Background,
                stroke:Muted,name:"Поиск по коду",padding:6,field:view.Query));
        }
        y=rect.Y+rect.Height+8;
        string Hint(string keys,string description)=>keys.Length==0?"":" · "+keys+" — "+description;
        string status=view.Status.Length>0 ? view.Status :
            (tab.Graph!=null ? "Блок-схема"+Hint(SearchKeys,"поиск") : "Lua/KRL · Tab — 4 пробела · Shift+Tab — убрать отступ")
            +Hint(SaveKeys,"сохранить")+".";
        parts.Add(Node("code-status",new(x,y,area.Width-196,34),Fit(status,area.Width-198),"status",name:status));
        parts.Add(Node("mode-code",new(x+area.Width-188,y,62,32),"Код","radio",tab.Convertible==true && tab.Graph!=null?()=>Command!("code.convert",tab.Id):null,selected:tab.Graph==null,padding:6));
        parts.Add(Node("mode-graph",new(x+area.Width-119,y,119,32),"Блок-схема","radio",
            ()=>Command!("code.convert",tab.Id),selected:tab.Graph!=null,disabled:!(tab.Convertible??tab.Lua) || tab.Graph!=null,padding:6));
    }
}
