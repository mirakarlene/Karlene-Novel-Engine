// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed record SliderValue(string Id,string Caption,int Initial) : FormValue(Id,Caption)
{
    internal int Value { get; set; } = Initial;
}

// Compact parameter forms share input routing, focus order and the menu
// overlay with the larger settings pages, while preserving their own metrics.
internal sealed partial class FormSurface
{
    private readonly Dictionary<string,(TextValue Input,UiRect Box)> paragraphs = [];
    private readonly Dictionary<string,(SliderValue Input,UiRect Box)> sliders = [];
    private string? sliding;
    internal bool Sliding => sliding!=null;
    internal bool Multiline(string key) => paragraphs.ContainsKey(key);

    internal void CompactButton(string id,UiRect box,string title,bool enabled=true,string? name=null,
        Action? execute=null,uint? fill=null,uint? ink=null,int size=12)
    {
        bool available=enabled && !disabled && popup==null;
        if (enabled) order.Add(id);
        if (available) actions.Add(id,execute ?? (()=>sheet.Invoke(id)));
        double inset = Math.Max(1,Math.Min(5,(box.Height-size-4)/2));
        parts.Add(Make(id,box,new("button",name ?? title,Disabled:!available,Action:"invoke"),
            Fit(title,box.Width-inset*2,size),size,available ? ink ?? Colors.Text : Colors.Muted,
            fill ?? Colors.Surface,Colors.Border,padding:inset));
    }

    internal void Presets(ChoiceValue list,UiRect box,string title,bool enabled)
    {
        choices[list.Key]=list;
        CompactButton(list.Key,box,"",enabled,title,()=>Open(list));
        Icon(list.Key+"/arrow",new(box.X+6,box.Y+5,14,14),"arrow",Colors.Muted);
    }

    internal void Compact(FormValue value,UiRect box,int size=12)
    {
        string key=value.Key;
        bool active=value.Enabled && !disabled && popup==null;
        if (value is TextValue { ReadOnly:true } text)
        {
            parts.Add(Make(key,box,new("text",value.Name,text.Text),text.Text,size,Colors.Muted,
                Colors.Background,Colors.Border,padding:3));
            return;
        }
        if (value.Enabled) order.Add(key);
        var ink=value.Enabled ? Colors.Text : Colors.Muted;
        switch (value)
        {
            case TextValue input:
                typing.Add(key);
                var edit = new UiSemantics("edit",input.Name,Disabled:!active,Action:"setValue");
                if (!input.Multiline)
                    parts.Add(Make(key,box,edit,size:size,ink:ink,editor:input.Editor,
                        fill:Colors.Background,outline:Colors.Border,padding:3));
                else Paragraph(input,box,edit,size);
                break;
            case FlagValue flag:
                if (active) actions[key]=()=>{flag.Checked=!flag.Checked; Changed(key);};
                parts.Add(Make(key,box,new("checkbox",flag.Name,Disabled:!active,Selected:flag.Checked,Action:"invoke")));
                Icon(key+"/check",new(box.X,box.Y+2,14,14),flag.Checked ? "checked" : "empty",ink);
                Label(key+"/caption",new(box.X+19,box.Y+1,box.Width-19,box.Height-1),flag.Name,size,ink,true);
                break;
            case ChoiceValue choice:
                choices[key]=choice;
                if (active) actions[key]=()=>Open(choice);
                parts.Add(Make(key,box,new("combobox",value.Name,choice.Text,Disabled:!active,Action:"invoke"),
                    Fit(choice.Text,box.Width-26,size),size,ink,Colors.Background,Colors.Border,padding:3));
                Icon(key+"/arrow",new(box.X+box.Width-19,box.Y+(box.Height-14)/2,14,14),"arrow",ink);
                break;
            case SliderValue slider:
                if (active) sliders[key]=(slider,box);
                parts.Add(Make(key,box,new("slider",slider.Name,slider.Value+"%",Disabled:!active,Action:"adjust")));
                Box(key+"/rail",new(box.X+4,box.Y+10,box.Width-8,3),Colors.Border);
                Box(key+"/thumb",new(box.X+(box.Width-8)*slider.Value/100,box.Y+2,8,19),ink);
                break;
        }
    }

    private void Paragraph(TextValue input,UiRect box,UiSemantics edit,int size)
    {
        var key=input.Key;
        paragraphs[key]=(input,box);
        // Keep one UiEditor for the whole buffer. Only move its clipped child,
        // so hit testing, selection and IME use the same coordinates as text.
        var layout=metrics.Shape(input.Text,size,box.Width-14);
        int page=(int)box.Height;
        int total=Math.Max(page,(int)Math.Ceiling(layout?.Metrics.Height ?? 0)+10);
        if (layout!=null && input.LastCaret!=input.Editor.Caret)
        {
            // The editor initializes its caret at the end. Show the start of
            // existing JSON until the user actually moves the caret.
            if (input.LastCaret>=0)
            {
                var caret=layout.Caret(input.Editor.Caret);
                input.Offset=Math.Clamp(input.Offset,(int)Math.Ceiling(caret.Y+caret.Height+8)-page,(int)caret.Y);
            }
            input.LastCaret=input.Editor.Caret;
        }
        input.MaxOffset=total-page;
        int first=input.Offset=Math.Clamp(input.Offset,0,total-page);
        Box(key+"/box",box,Colors.Background,Colors.Border);
        Group("scroll/"+key,box,()=>
        {
            parts.Add(Make(key,new(0,-first,box.Width-6,total),edit,size:size,padding:4,wrap:true,editor:input.Editor));
            if (total>page) Box(key+"/thumb",new(box.Width-5,first*box.Height/total,4,Math.Max(3,page*box.Height/total)),Colors.Muted);
        },new(first,page,total),input.Name);
    }

    // Nested editors are laid out in their group's coordinates. Wheel input
    // arrives in window coordinates and must not steal the outer list's wheel.
    internal void PlaceParagraph(string key,UiRect area)
    {
        var (input,box)=paragraphs[key];
        double top=Math.Max(0,box.Y),bottom=Math.Min(area.Height,box.Y+box.Height);
        paragraphs[key]=(input,new(area.X+box.X,area.Y+top,box.Width,Math.Max(0,bottom-top)));
    }

    private bool ScrollParagraph(double x,double y,int steps)
    {
        foreach (var (input,box) in paragraphs.Values)
            if (box.Contains(x,y))
            {
                int next=Math.Clamp(input.Offset-steps*40,0,input.MaxOffset);
                if (next==input.Offset) continue;
                input.Offset=next;
                return true;
            }
        return false;
    }

    internal bool BeginSlide(string key,double x)
    {
        if (!sliders.ContainsKey(key)) return false;
        sliding=key;
        return Slide(x);
    }
    internal bool Slide(double x)
    {
        if (sliding==null || !sliders.TryGetValue(sliding,out var item)) return false;
        item.Input.Value=Math.Clamp((int)Math.Round((x-item.Box.X-4)*100/(item.Box.Width-8)),0,100);
        Changed(sliding);
        return true;
    }
    internal void EndSlide() => sliding=null;
    private bool SlideKey((SliderValue Input,UiRect Box) item,UiKey key)
    {
        int step=key switch
        {
            UiKey.Left or UiKey.Down=>-1,UiKey.Right or UiKey.Up=>1,
            UiKey.PageUp=>10,UiKey.PageDown=>-10,UiKey.Home=>-100,UiKey.End=>100,_=>0
        };
        if (step==0) return false;
        item.Input.Value=Math.Clamp(item.Input.Value+step,0,100);
        sheet.Changed(item.Input.Key);
        return true;
    }
}
