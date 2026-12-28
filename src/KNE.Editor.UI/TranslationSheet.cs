// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed record FileTile(string Title,string Extension,string Symbol,uint Color,bool Folder=false,bool Placeholder=false)
{
    internal void Draw(FormSurface s,string key,double x,double y)
    {
        string icon=Folder?"folder":Extension switch {".lua"=>"lua",".vlua"=>"vlua",_=>"paper"};
        s.Icon(key+"/icon",new(x,y,32,32),icon,Color);
        string? glyph=Symbol switch { "▶"=>"video","◇"=>"graph","◈"=>"shader","▧"=>"picture","♪"=>"music",_=>null };
        if(glyph!=null) s.Icon(key+"/glyph",new(x,y,32,32),glyph,Color);
        else if(Symbol.Length>0) s.Label(key+"/mark",new(x+(32-s.Measure(Symbol,13))/2,y+11,26,19),Symbol,13,Color);
    }
}
internal sealed record TranslationLine(string Source,string Location,string Heading,string Id,TextValue Field)
{
    internal double Top,Height,SourceHeight,FieldHeight;
    internal bool Measured;
}

internal sealed class TranslationSheet(string original,string[] languages,FileTile[] formats,FormColors colors)
    : TransferForm("Диалоги / переводы",colors)
{
    internal TextValue Language { get; }=new("language","Код языка перевода",languages[0]);
    private readonly ChoiceValue list=new("languages","Языки перевода",languages,0);
    private TranslationLine[] lines=[];
    private string target="";
    private double measuredWidth;
    internal string Status { get; set; }="";
    internal Action<int,string> Edit { get; set; }=(_,_)=>{};

    internal void Present(string code,string title,TranslationLine[] rows,bool reset)
    {
        if(reset)
        {
            Language.Replace(code);
            list.Index=Array.IndexOf(languages,code);
            Content.First=0;
        }
        lines=rows;
        target=title;
    }

    private static int Index(string? key) => key?.StartsWith("row/")==true && int.TryParse(key.AsSpan(4),out int i) ? i : -1;
    internal override void Changed(string key)
    {
        Error="";
        if(key=="languages") { Language.Replace(list.Text); NextFocus="language"; }
        int i=Index(key);
        if(i<0) return;
        var line=lines[i];
        if(line.Field.Text.Length>16000)
        {
            line.Field.Replace(line.Field.Text[..(char.IsHighSurrogate(line.Field.Text[15999])?15999:16000)]);
            Error="Перевод строки ограничен 16 000 символами.";
        }
        Edit(i,line.Field.Text);
        foreach(var other in lines)
        {
            if(other.Id!=line.Id) continue;
            other.Measured=false;
            if(!ReferenceEquals(other,line)) other.Field.Replace(line.Field.Text);
        }
    }

    // Only visible rows are mounted. Tab must also reach the next unmounted
    // editor and enter the list at its logical ends after manual scrolling.
    internal override bool Key(string? focused,UiKey key,bool shift)
    {
        int i=Index(focused);
        if(key==UiKey.Tab && lines.Length>0)
        {
            int targetIndex=i>=0 ? i+(shift?-1:1) :
                focused=="save" && shift ? lines.Length-1 :
                focused=="target/"+(formats.Length-1) && !shift ? 0 : -1;
            if((uint)targetIndex<lines.Length)
            {
                var row=lines[targetIndex];
                if(row.Top<Content.First || row.Top+row.Height>Content.First+Content.Page)
                    Content.First=(int)row.Top;
                NextFocus=row.Field.Key;
                return true;
            }
        }
        if(key==UiKey.Escape) { Send("cancel"); return true; }
        if(focused=="language" && key==UiKey.Enter) { Send("select"); return true; }
        return i<0 && focused is not ("language" or "languages") && Content.Navigate(key);
    }

    internal override void Draw(FormSurface s,double w,double h)
    {
        double col=(w-50)/2,x=32+col;
        s.Label("original",new(18,18,col,30),original,18);
        for(int i=0;i<formats.Length;i++)
        {
            var f=formats[i];
            s.CompactButton("source/"+i,new(18+i*44,52,40,40),"",name:"Экспорт оригинала "+f.Extension);
            f.Draw(s,"source/"+i,22+i*44,56);
        }
        s.Field(Language,new(x,18,col-114,30));
        s.Presets(list,new(x+col-114,18,26,30),"Языки перевода",true);
        s.Button("select",new(x+col-82,18,82,30),"Выбрать");
        s.Label("targetLanguage",new(x,52,col,23),target,14,Colors.Muted);
        s.Button("import",new(x,78,88,36),"Импорт…");
        for(int i=0;i<formats.Length;i++)
        {
            var f=formats[i];
            s.CompactButton("target/"+i,new(x+94+i*44,78,40,40),"",name:"Экспорт перевода "+f.Extension);
            f.Draw(s,"target/"+i,x+98+i*44,82);
        }
        string status=Error!="" ? Error : Status;
        double footer=Math.Clamp(s.Height(status,w-310),32,100);
        s.Label("status",new(18,h-footer-18,w-310,footer),status,14,Error!=""?Colors.Text:Colors.Muted,true,true);
        double top=0;
        foreach(var row in lines)
        {
            if(!row.Measured || measuredWidth!=col)
            {
                row.SourceHeight=Math.Max(34,s.Height(row.Source,col-12)+12);
                row.FieldHeight=Math.Clamp(s.Height(row.Field.Text,col-46)+12,34,170);
                row.Height=Math.Max(row.SourceHeight+22,row.FieldHeight)+14+(row.Heading==""?0:38);
                row.Measured=true;
            }
            row.Top=top;
            top+=row.Height;
        }
        measuredWidth=col;
        UiRect area=new(18,128,w-36,h-158-footer);
        Content.Draw(s,area,top,"Строки перевода",first=>
        {
            foreach(var row in lines)
            {
                if(row.Top>=first+area.Height) break;
                if(row.Top+row.Height<=first) continue;
                string k=row.Field.Key;
                double y=row.Top-first;
                if(row.Heading!="")
                {
                    s.Label(k+"/heading",new(0,y+8,area.Width-8,26),row.Heading,16);
                    y+=38;
                }
                s.Box(k+"/sourceBox",new(0,y,col,row.SourceHeight),Colors.Surface);
                s.Label(k+"/source",new(6,y+6,col-12,row.SourceHeight-10),row.Source,wrap:true);
                s.Label(k+"/location",new(5,y+row.SourceHeight+2,col-10,20),s.Fit(row.Location,col-10,11),11,Colors.Muted);
                s.Label(k+"/open",new(col+14,y+5,12,24),"«");
                s.Compact(row.Field,new(col+26,y,col-32,row.FieldHeight),14);
                s.PlaceParagraph(k,area);
                if(row.Field.Text=="") s.Label(k+"/hint",new(col+34,y+6,col-48,22),"Введите перевод",14,Colors.Muted);
                s.Label(k+"/close",new(2*col-4,y+row.FieldHeight-25,12,24),"»");
            }
        });
        s.Button("save",new(w-278,h-50,166,32),"Сохранить перевод");
        s.Button("cancel",new(w-106,h-50,88,32),"Закрыть");
    }
}
