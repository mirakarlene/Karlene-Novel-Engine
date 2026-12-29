// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed partial class BrowserPanel
{
    internal SpeakerPalette? SpeakerColor { get; private set; }
    internal UiRect PickerBox { get; private set; }
    internal bool Picking=>SpeakerColor!=null || characters!=null;
    internal bool? RgbPreference { get; set; }
    internal Action<bool>? RememberFormat { get; set; }
    private string? colorDrag;
    private double anchorX,anchorY;
    private string[]? characters;
    private int characterIndex,firstCharacter;
    private Action<int>? chooseCharacter;
    private const int Rows=9;

    internal void OpenColor(string? color,Action<string> apply)
    {
        var anchor=Frame.Nodes.First(n=>n.Key=="speakerPalette").Bounds;
        (anchorX,anchorY)=View.Projection.ToLocal(anchor.X+anchor.Width,anchor.Y+anchor.Height);
        SpeakerColor=new(color,RgbPreference,apply);
        Layout();
        Focus("picker-0");
    }

    internal void OpenCharacters(string[] labels,int current,Action<int> apply)
    {
        characters=labels;
        characterIndex=Math.Max(current,0);
        firstCharacter=Math.Max(0,characterIndex-Rows+1);
        chooseCharacter=apply;
        Layout();
        Focus(labels.Length==0?"picker-cancel":"picker-row-"+characterIndex);
    }

    internal void ClosePicker(bool apply=false)
    {
        var color=SpeakerColor;
        var choose=chooseCharacter;
        colorDrag=null;
        SpeakerColor=null;
        characters=null;
        chooseCharacter=null;
        Root.Input.CancelPress();
        if (apply && color!=null && color.Error==null)
        {
            color.Apply(color.Result);
            RgbPreference=color.Rgb;
            RememberFormat?.Invoke(color.Rgb);
        }
        else if (apply) choose?.Invoke(characterIndex);
        Layout();
        Focus(color!=null?"speakerPalette":"chooseSpeaker");
    }

    private void PickerLayout(double width,double height)
    {
        if (characters is {} entries)
        {
            double h=Math.Clamp(entries.Length*36,160,Rows*36)+174;
            double left=(width-430)/2,top=(height-h)/2;
            PickerBox=new(left,top,430,h);
            parts.Add(Node("picker-frame",PickerBox,role:"group",name:"Персонажи сценария",fill:Surface,stroke:Muted));
            parts.Add(Node("picker-title",new(left+20,top+18,390,32),"Персонажи сценария",size:20));
            for (int i=firstCharacter;i<Math.Min(entries.Length,firstCharacter+Rows);i++)
            {
                int index=i;
                Button("picker-row-"+i,new(left+20,top+58+(i-firstCharacter)*36,390,34),Fit(entries[i],374),
                    ()=>{characterIndex=index; Layout();},i==characterIndex,name:entries[i]);
            }
            parts.Add(Node("picker-hint",new(left+20,top+h-110,390,52),entries.Length==0?
                "Профилей пока нет. Добавьте блок «Персонаж» и настройте его.":
                "Регистрация профиля должна выполниться до этой реплики. Несохранённые правки текущей схемы имеют приоритет.",wrap:true));
            parts.Add(Node("picker-apply",new(left+208,top+h-50,98,32),"Выбрать","button",()=>ClosePicker(true),
                Background,Muted,padding:6,disabled:entries.Length==0));
            Button("picker-cancel",new(left+312,top+h-50,98,32),"Отмена",()=>ClosePicker());
            return;
        }
        if (SpeakerColor is not {} p) return;
        var x=Math.Clamp(anchorX-302,0,width-302)+11;
        var y=Math.Clamp(anchorY,0,height-324)+11;
        PickerBox=new(x-11,y-11,302,324);
        parts.Add(Node("picker-frame",PickerBox,role:"group",name:"Палитра цвета имени",fill:Surface,stroke:Muted));
        parts.Add(Node("picker-tone",new(x,y,280,128),role:"slider",click:()=>{},name:"Насыщенность и яркость"));
        parts.Add(Node("picker-hue",new(x,y+136,280,20),role:"slider",click:()=>{},name:"Оттенок"));
        parts.Add(Node("picker-preview",new(x+250,y+164,30,30),fill:p.Color,stroke:Muted));
        string[] labels=["HEX","R","G","B"];
        string[] names=["Цвет HEX","Красный, от 0 до 255","Зелёный, от 0 до 255","Синий, от 0 до 255"];
        for (int i=0;i<4;i++)
        {
            double left=i==0?x:x+(i-1)*95,top=y+(i==0?164:202),label=i==0?42:18;
            parts.Add(Node("picker-label-"+i,new(left,top+6,label,24),labels[i]));
            parts.Add(Node("picker-"+i,new(left+label,top,i==0?200:72,30),role:"edit",fill:Background,
                stroke:Muted,name:names[i],field:p.Channels[i],padding:5));
        }
        parts.Add(Node("picker-error",new(x,y+234,280,32),p.Error??"",role:"status",size:12,wrap:true));
        parts.Add(Node("picker-format",new(x,y+268,69,32),p.Rgb?"RGB":"HEX","combobox",
            ()=>{p.ChoosingFormat=!p.ChoosingFormat;Layout();},Background,Muted,name:"Формат цвета",padding:6));
        parts.Add(Node("picker-apply",new(x+79,y+268,113,32),"Применить","button",()=>ClosePicker(true),
            Background,Accent,padding:6,disabled:p.Error!=null));
        Button("picker-cancel",new(x+198,y+268,82,32),"Отмена",()=>ClosePicker());
        if (p.ChoosingFormat)
            for(int i=0;i<2;i++)
            {
                bool rgb=i==1;
                Button("picker-format-"+i,new(x,y+204+32*i,69,32),rgb?"RGB":"HEX",
                    ()=>{p.Rgb=rgb;p.ChoosingFormat=false;Layout();Focus("picker-format");},p.Rgb==rgb);
            }
    }

    private void EditColor(string key)
    {
        if (SpeakerColor is {} p && key.StartsWith("picker-") && int.TryParse(key[7..],out int i))
        {
            p.Edit(i);
            Layout();
        }
    }

    internal void PickerPointer(double px,double py,bool down,bool release)
    {
        var (x,y)=View.Projection.ToLocal(px,py);
        if (down)
        {
            if (!PickerBox.Contains(x,y)) { ClosePicker(); return; }
            var key=Frame.Hit(px,py)?.Key;
            if (key?.StartsWith("picker-")!=true) return;
            if (key is "picker-tone" or "picker-hue") { colorDrag=key; Focus(key); }
            else Root.Input.Press(px,py);
        }
        if (colorDrag!=null && SpeakerColor is {} c)
        {
            if (colorDrag=="picker-tone") c.Set(c.Hue,(x-PickerBox.X-11)/280,1-(y-PickerBox.Y-11)/128);
            else c.Set((x-PickerBox.X-16)/270*360,c.Saturation,c.Brightness);
            Layout();
        }
        else if (release) Root.Input.Release(px,py);
        else if (!down && Root.Input.Captured!=0) Root.Input.Drag(px,py);
        if (release) colorDrag=null;
        Root.TryPresent();
    }

    internal void ScrollCharacters(int steps)
    {
        if (characters==null) return;
        firstCharacter=Math.Clamp(firstCharacter-steps,0,Math.Max(0,characters.Length-Rows));
        Layout();
    }

    private void PickerKey(UiKey key,bool shift,IUiClipboard? clipboard)
    {
        if (key==UiKey.Escape)
        {
            if (SpeakerColor is { ChoosingFormat:true } c) { c.ChoosingFormat=false; Layout(); Focus("picker-format"); }
            else ClosePicker();
        }
        else if (key==UiKey.Tab)
        {
            var keys=Frame.Nodes.Where(n=>n.Key.StartsWith("picker-") && !n.Semantics.Disabled && n.Semantics.Action!=null)
                .Select(n=>n.Key).ToArray();
            Focus(keys[(Array.IndexOf(keys,Focused)+keys.Length+(shift?-1:1))%keys.Length]);
        }
        else if (characters is {Length:>0} list && key is UiKey.Up or UiKey.Down)
        {
            characterIndex=Math.Clamp(characterIndex+(key==UiKey.Up?-1:1),0,list.Length-1);
            firstCharacter=Math.Clamp(firstCharacter,Math.Max(0,characterIndex-Rows+1),characterIndex);
            Layout();
            Focus("picker-row-"+characterIndex);
        }
        else if (SpeakerColor is {} p && Focused is "picker-hue" or "picker-tone" &&
            key is UiKey.Left or UiKey.Right or UiKey.Up or UiKey.Down)
        {
            int dx=key==UiKey.Left?-1:key==UiKey.Right?1:0,dy=key==UiKey.Down?-1:key==UiKey.Up?1:0;
            if (Focused=="picker-hue") p.Set(p.Hue+dx+dy,p.Saturation,p.Brightness);
            else p.Set(p.Hue,p.Saturation+dx*.01,p.Brightness+dy*.01);
            Layout();
        }
        else Root.Input.Key(key,shift,clipboard:clipboard);
        Root.TryPresent();
    }
}
