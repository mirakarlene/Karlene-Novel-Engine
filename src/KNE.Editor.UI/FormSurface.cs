// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed record FormColors(uint Background,uint Surface,uint Text,uint Border,uint Muted,
    uint Selection,uint Accent);

internal abstract record FormValue(string Key,string Name)
{
    internal bool Enabled { get; set; } = true;
}

internal sealed record TextValue(string Id,string Caption,string Initial,bool ReadOnly = false,bool Multiline=false) : FormValue(Id,Caption)
{
    internal UiEditor Editor { get; private set; } = new(Initial,singleLine:!Multiline);
    internal int Offset, MaxOffset, LastCaret = -1;
    internal string Text => Editor.Value;
    internal void Replace(string text) => Editor = new(text,singleLine:!Multiline);
}

internal sealed record FlagValue(string Id,string Caption,bool Initial) : FormValue(Id,Caption)
{
    internal bool Checked { get; set; } = Initial;
}

internal sealed record ChoiceValue(string Id,string Caption,string[] Options,int Initial) : FormValue(Id,Caption)
{
    internal int Index { get; set; } = Initial;
    internal string Text => (uint)Index < (uint)Options.Length ? Options[Index] : "";
}

// Retain the editors, including selection and undo, in the draft. Rebuilding
// layout for a new DPI, palette or visible page never writes a setting.
internal abstract class FormSheet
{
    internal abstract FormColors Colors { get; }
    internal abstract string Title { get; }
    internal abstract void Draw(FormSurface surface,double width,double height);
    internal abstract void Invoke(string action);
    internal virtual void Changed(string key) { }
    internal virtual void Scroll(string key,int first) { }
    internal virtual bool Key(string? focused,UiKey key,bool shift) => false;
    internal virtual bool Wheel(double x,double y,int steps) => false;
    internal virtual void Reveal(string key) { }
    internal string? NextFocus { get; set; }
}

internal sealed partial class FormSurface(IUiTextMetrics metrics)
{
    private sealed record Part(UiVisual Visual,FormSurface Owner,string Key);
    private sealed class Element : UiComponent<Part>
    {
        protected override UiVisual Describe() => Parameters.Visual;
        protected override void OnEdited() => Parameters.Owner.Changed(Parameters.Key);
        protected override void OnScroll(int first) => Parameters.Owner.Scroll(Parameters.Key,first);
    }

    private readonly Dictionary<string,Action> actions = [];
    private readonly List<string> order = [];
    private readonly Dictionary<string,ChoiceValue> choices = [];
    private readonly HashSet<string> typing = [];
    private List<UiElement> parts = [];
    private FormSheet sheet = null!;
    private Action redraw = null!;
    private ChoiceValue? popup;
    private UiRect anchor;
    private int first,highlight,page;
    private bool disabled;
    internal FormColors Colors => sheet.Colors;
    internal bool Typing(string? key) => key != null && typing.Contains(key);
    internal double Measure(string text,int size = 14) => metrics.Measure(text,size).Width;
    // Preserve the full accessible name while shortening a visual file path.
    internal string Fit(string text,double width,int size=14)
    {
        if (Measure(text,size)<=width) return text;
        int low=0, high=text.Length;
        while (low+1<high)
        {
            int mid=(low+high)/2;
            if (Measure(text[..mid]+"…",size)<=width) low=mid;
            else high=mid;
        }
        if (low>0 && char.IsHighSurrogate(text[low-1])) low--;
        return text[..low]+"…";
    }

    internal double Height(string text,double width,int size = 14) =>
        Math.Ceiling(metrics.Shape(text,size,Math.Max(1,width))?.Metrics.Height ?? size+6);

    internal UiElement Build(FormSheet model,double width,double height,Action layout,bool blocked)
    {
        sheet = model;
        redraw = layout;
        disabled = blocked;
        actions.Clear();
        order.Clear();
        typing.Clear();
        choices.Clear();
        paragraphs.Clear();
        sliders.Clear();
        parts = [];
        model.Draw(this,width,height);
        if (popup != null && !choices.ContainsKey(popup.Key)) popup = null;
        if (popup != null) Menu(width,height);
        return Make("form",new(0,0,width,height),new("group",model.Title),fill:Colors.Background,children:parts.ToArray());
    }

    private UiElement Make(string key,UiRect rect,UiSemantics semantics,string text="",int size=14,
        uint? ink=null,uint? fill=null,uint? outline=null,UiEditor? editor=null,UiElement[]? children=null,
        double padding=0,bool wrap=false,double scale=1,string? image=null,bool focusOutline=true)
    {
        var visual = new UiVisual(new(Width:rect.Width,Height:rect.Height,Padding:padding),
            new(rect.X,rect.Y,Scale:scale),semantics,HitTest:!semantics.Disabled && semantics.Action != null,
            Fill:fill,Outline:outline,FocusColor:focusOutline?Colors.Accent:null,Editor:editor,Image:image,
            Text:text.Length == 0 && editor == null ? null : new(text,size,ink ?? Colors.Text,wrap));
        return UiElement.Create<Element,Part>(key,new(visual,this,key),children ?? []);
    }

    internal void Box(string key,UiRect rect,uint fill,uint? border=null) =>
        parts.Add(Make(key,rect,default,fill:fill,outline:border));

    internal void Label(string key,UiRect rect,string text,int size=14,uint? ink=null,bool wrap=false,bool status=false) =>
        parts.Add(Make(key,rect,new(status ? "status" : "text",text),text,size,ink,wrap:wrap));

    internal void Icon(string key,UiRect rect,string symbol,uint color,string? name=null) =>
        parts.Add(Make(key,rect,name==null ? default : new("image",name),image:$"form/{symbol}/{color:X8}"));

    internal void Group(string key,UiRect box,Action content,UiScroll? scroll=null,string? name=null,double scale=1,string? role=null)
    {
        var previous = parts;
        parts = [];
        content();
        var children = parts.ToArray();
        parts = previous;
        parts.Add(Make(key,box,new(role ?? (scroll == null ? "group" : "scroll"),name,Scroll:scroll),children:children,scale:scale));
    }

    internal void Button(string key,UiRect box,string title,bool enabled=true,bool? selected=null,
        string? name=null,Action? command=null,string role="button",bool skip=false)
    {
        bool available = enabled && !disabled && popup == null;
        if (enabled && !skip) order.Add(key);
        if (available) actions.Add(key,command ?? (() => sheet.Invoke(key)));
        var semantics = new UiSemantics(role,name ?? title,Disabled:!available,Selected:selected,
            Action:role=="radio"?"select":"invoke",SkipTab:skip);
        parts.Add(Make(key,box,semantics,title,ink:enabled ? Colors.Text : Colors.Muted,
            fill:selected == true ? Colors.Selection : Colors.Surface,outline:selected == true ? Colors.Accent : Colors.Border,
            padding:Math.Max(2,Math.Min(7,(box.Height-20)/2)),wrap:true));
    }

    internal void Field(FormValue value,UiRect box)
    {
        bool enabled = value.Enabled;
        string key = value.Key;
        if (value is TextValue input)
        {
            if (input.ReadOnly)
            {
                parts.Add(Make(key,box,new("text",value.Name,input.Text,Disabled:!enabled),input.Text,
                    fill:Colors.Background,outline:Colors.Border,padding:5));
                return;
            }
            if (enabled) order.Add(key);
            typing.Add(key);
            parts.Add(Make(key,box,new("edit",value.Name,Disabled:!enabled || disabled || popup != null,
                Action:"setValue"),editor:input.Editor,fill:Colors.Background,outline:Colors.Border,padding:5));
        }
        else if (value is FlagValue flag)
        {
            Button(key,box,"      "+flag.Name,enabled,flag.Checked,flag.Name,
                () => { flag.Checked = !flag.Checked; Changed(key); },"checkbox");
            Icon(key+"/check",new(box.X+5,box.Y+7,16,16),flag.Checked ? "checked" : "empty",Colors.Text);
        }
        else if (value is ChoiceValue choice)
        {
            choices[key] = choice;
            Button(key,box,Fit(choice.Text,box.Width-32),enabled,name:value.Name+" · "+choice.Text,
                command:() => Open(choice));
            Icon(key+"/arrow",new(box.X+box.Width-22,box.Y+9,16,16),"arrow",Colors.Muted);
        }
    }

    private void Changed(string key)
    {
        sheet.Changed(key);
        redraw();
    }

    internal void Execute(string key,UiRect rect)
    {
        if (!actions.TryGetValue(key,out var action)) return;
        anchor = rect;
        action();
        redraw();
    }

    internal void Scroll(string key,int offset)
    {
        if (key.StartsWith("scroll/") && paragraphs.TryGetValue(key[7..],out var entry))
        { entry.Input.Offset=offset; redraw(); return; }
        if (popup == null) sheet.Scroll(key,offset);
        else if (key == "options") first = Math.Clamp(offset,0,Math.Max(0,popup.Options.Length-page));
        redraw();
    }

    private void Open(ChoiceValue choice)
    {
        if (choice.Options.Length == 0) return;
        popup = choice;
        highlight = Math.Max(0,choice.Index);
        first = Math.Max(0,highlight-3);
    }

    private void Dismiss(int? index=null)
    {
        var value = popup!;
        popup = null;
        sheet.NextFocus = value.Key;
        if (index != null)
        {
            value.Index = index.Value;
            sheet.Changed(value.Key);
        }
    }

    private void Menu(double w,double h)
    {
        var choice = popup!;
        var labels = choice.Options;
        page = Math.Min(8,labels.Length);
        first = Math.Clamp(first,0,labels.Length-page);
        double width = Math.Min(w,Math.Max(anchor.Width,labels.Max(s => Measure(s))+28));
        double x = Math.Clamp(anchor.X,0,w-width);
        double y = anchor.Y+anchor.Height+page*32 <= h ? anchor.Y+anchor.Height : Math.Max(0,anchor.Y-page*32);
        actions["dismiss-options"] = () => Dismiss();
        parts.Add(Make("dismiss-options",new(0,0,w,h),new("button","Закрыть список",Action:"invoke",SkipTab:true)));
        Group("options",new(x,y,width,page*32),() =>
        {
            for (int i=first;i<first+page;i++)
            {
                int index = i;
                string key = "option/"+i;
                actions[key] = () => Dismiss(index);
                parts.Add(Make(key,new(0,(i-first)*32,width,32),new("row",labels[i],Selected:i == highlight,Action:"select"),
                    labels[i],fill:i == highlight ? Colors.Selection : Colors.Surface,outline:Colors.Border,padding:5));
            }
        },new(first,page,labels.Length),choice.Name);
    }

    internal bool Wheel(double x,double y,int steps)
    {
        if (popup != null) Scroll("options",first-steps*3);
        else if (ScrollParagraph(x,y,steps)) redraw();
        else if (sheet.Wheel(x,y,steps)) redraw();
        return true;
    }

    internal bool Key(string? focused,UiKey key,bool shift)
    {
        if (disabled) return true;
        if (popup is {} menu)
        {
            if (key is UiKey.Enter or UiKey.Space) Dismiss(highlight);
            else if (key is UiKey.Escape or UiKey.Tab) Dismiss();
            else
            {
                highlight = Math.Clamp(key switch
                {
                    UiKey.Up => highlight-1, UiKey.Down => highlight+1,
                    UiKey.PageUp => highlight-page, UiKey.PageDown => highlight+page,
                    UiKey.Home => 0, UiKey.End => menu.Options.Length-1, _ => highlight
                },0,menu.Options.Length-1);
                first = Math.Clamp(first,highlight-page+1,highlight);
            }
        }
        else if (focused != null && sliders.TryGetValue(focused,out var slider) && SlideKey(slider,key)) { }
        else if (sheet.Key(focused,key,shift)) { }
        else if (key == UiKey.Tab && order.Count > 0)
        {
            int index = focused == null ? -1 : order.IndexOf(focused);
            if (index < 0 && shift) index = 0;
            string target = order[(index+(shift ? -1 : 1)+order.Count)%order.Count];
            sheet.Reveal(target);
            sheet.NextFocus = target;
        }
        else if (focused != null && choices.TryGetValue(focused,out var value) && key is UiKey.Up or UiKey.Down)
        {
            // Projects without any shader graphs still show the custom
            // transition selector. There is no valid index to step to.
            if (value.Options.Length==0) return true;
            value.Index = Math.Clamp(value.Index+(key == UiKey.Up ? -1 : 1),0,value.Options.Length-1);
            sheet.Changed(focused);
        }
        else return false;
        redraw();
        return true;
    }
}
