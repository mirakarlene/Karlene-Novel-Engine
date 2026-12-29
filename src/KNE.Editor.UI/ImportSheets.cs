// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed class ImportPicker(FileTile[] tiles,FormColors colors,bool create=false) : TransferForm(create?"Создать файл":"Импорт файла",colors)
{
    internal override bool Resizable => false;
    internal override void Draw(FormSurface s,double w,double h)
    {
        int columns=create?3:4;
        for(int i=0;i<tiles.Length;i++)
        {
            var tile=tiles[i];
            string id="format/"+i;
            double x=19+i%columns*154,y=19+i/columns*94;
            s.Button(id,new(x,y,148,82),"",name:tile.Title+" "+tile.Extension);
            if(tile.Placeholder)
            {
                Center(s,id+"/title",new(x,y+21,148,40),"…",26);
                continue;
            }
            double top=y+(tile.Extension==""?12:5);
            tile.Draw(s,id,x+58,top);
            Center(s,id+"/title",new(x,top+34,148,22),tile.Title);
            if(tile.Extension!="") Center(s,id+"/type",new(x,top+54,148,22),tile.Extension);
        }
        s.Button("cancel",new(w/2-43,h-46,86,30),"Отмена");
    }
}

internal sealed class ScriptReviewSheet(string file,string source,string converted,string warnings,FormColors colors)
    : TransferForm("Экспериментальный импорт — "+file,colors)
{
    private const string Note="Экспериментальная функция: адаптация может содержать ошибки и терять возможности исходного сценария. Используйте осторожно. Проверьте и отредактируйте KRL перед сохранением. Исходный файл не изменяется.";
    internal Editing.CodeBuffer Code { get; }=new(converted);
    internal CodeView View => view ??= new(Code);
    private CodeView? view;
    private readonly TextViewport notes=new("warnings");
    private readonly SliderValue divider=new("divider","Ширина исходного сценария",50);
    internal override void Invoke(string action)
    {
        if(action=="save" && string.IsNullOrWhiteSpace(Code.Text))
        {
            Error="Добавьте код адаптации перед сохранением.";
            notes.First=0;
            NextFocus="code";
            return;
        }
        base.Invoke(action);
    }
    internal override void Scroll(string key,int first)
    {
        if(key=="warnings") notes.First=first;
        else base.Scroll(key,first);
    }
    internal override bool Wheel(double x,double y,int steps)
    {
        if(notes.Area.Contains(x,y)) notes.First-=steps*42;
        else if(Content.Area.Contains(x,y)) Content.First-=steps*42;
        return true;
    }
    internal override bool Key(string? focused,UiKey key,bool shift) =>
        focused=="code" && key!=UiKey.Escape ? false : base.Key(focused,key,shift);

    internal override void Draw(FormSurface s,double w,double h)
    {
        double banner=s.Height(Note,w-56)+24;
        s.Box("banner",new(16,16,w-32,banner),0xffffe3a1);
        s.Label("note",new(28,28,w-56,banner-24),Note,14,0xff503400,true);
        double y=16+banner+12;
        double left=Math.Clamp((w-40)*divider.Value/100,190,w-320),right=w-40-left;
        s.Label("originalTitle",new(16,y,left,24),s.Fit("Исходный сценарий — "+file,left));
        s.Label("adaptedTitle",new(24+left,y,right,24),"Адаптация KRL — можно редактировать");
        y+=27;
        double body=h-170-y;
        Content.Text(s,new(16,y,left,body),source,"Исходный сценарий — "+file);
        s.Splitter(divider,new(16+left,y,8,body),new(16,y,w-32,body));
        s.CodeField(View,new(24+left,y,right,body));
        notes.Text(s,new(16,h-160,w-32,100),Error!=""?Error:warnings,"Предупреждения импорта");
        s.Button("save",new(w-320,h-50,206,34),"Сохранить адаптацию…");
        s.Button("cancel",new(w-106,h-50,90,34),"Отмена");
    }
}

internal sealed partial class FormSurface
{
    internal void CodeField(CodeView view,UiRect area)
    {
        typing.Add("code");
        order.Add("code");
        view.Light=(Colors.Background & 0xff)>128;
        parts.Add(view.Build(metrics,"code","Адаптация KRL — можно редактировать",area,
            CodeFocused,false,disabled || popup!=null));
    }
    internal bool CodeFocused { get; set; }

    // Use the narrow handle for hit testing, but map drag positions to the
    // whole column pair. Existing slider routing also supports arrow keys.
    internal void Splitter(SliderValue divider,UiRect handle,UiRect range)
    {
        order.Add(divider.Key);
        sliders[divider.Key]=(divider,range);
        parts.Add(Make(divider.Key,handle,new("slider",divider.Name,divider.Value+"%",Action:"adjust"),
            fill:Colors.Border));
    }
}
