// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

// Offsets are in logical pixels, including for accessibility scroll requests.
// Re-clamp after wrapping changes on resize or when replacing the document.
internal sealed class TextViewport(string key)
{
    internal int First { get; set; }
    internal int Page { get; private set; }
    internal int Total { get; private set; }
    internal UiRect Area { get; private set; }

    internal void Draw(FormSurface s,UiRect area,double height,string name,Action<int> draw)
    {
        Area=area;
        Page=(int)area.Height;
        Total=Math.Max(Page,(int)Math.Ceiling(height));
        First=Math.Clamp(First,0,Total-Page);
        s.Group(key,area,()=>
        {
            draw(First);
            if(Total>Page) s.Box(key+"/bar",new(area.Width-5,First*area.Height/Total,4,Math.Max(3,Page*area.Height/Total)),s.Colors.Muted);
        },new(First,Page,Total),name);
    }

    internal void Text(FormSurface s,UiRect area,string text,string name)
    {
        double height=s.Height(text,area.Width-18);
        s.Box(key+"/border",area,s.Colors.Surface,s.Colors.Border);
        Draw(s,area,height+12,name,first=>
            s.Label(key+"/text",new(6,6-first,area.Width-18,height),text,wrap:true));
    }

    internal bool Navigate(UiKey input)
    {
        int? target=input switch
        {
            UiKey.PageUp=>First-Page,UiKey.PageDown=>First+Page,UiKey.Home=>0,UiKey.End=>Total,
            UiKey.Up=>First-32,UiKey.Down=>First+32,_=>null
        };
        if(target==null) return false;
        First=target.Value;
        return true;
    }
}

internal abstract class TransferForm(string title,FormColors colors) : CommandForm(title,colors)
{
    internal virtual bool Resizable => true;
    protected TextViewport Content { get; } = new("content");
    internal override void Scroll(string key,int first) => Content.First=first;
    internal override bool Wheel(double x,double y,int steps) { Content.First-=steps*48; return true; }
    internal override bool Key(string? focused,UiKey key,bool shift) =>
        Content.Navigate(key) || base.Key(focused,key,shift);
}

internal sealed class LuaReport(string file,string message,FormColors colors) : TransferForm("Проверка Lua · "+file,colors)
{
    internal override void Draw(FormSurface s,double w,double h) =>
        Content.Text(s,new(12,12,w-24,h-24),message,"Результат компиляции");
}

internal enum NoticeButtons { Ok, OkCancel, YesNo, YesNoCancel }
internal enum NoticeIcon { None, Error, Warning, Information, Question }
internal sealed record Notice(string Title,string Text,NoticeIcon Icon,NoticeButtons Buttons=NoticeButtons.Ok,string? Preferred=null)
{
    internal string[] Options => Buttons switch
    {
        NoticeButtons.YesNo=>["yes","no"],NoticeButtons.YesNoCancel=>["yes","no","cancel"],
        NoticeButtons.OkCancel=>["ok","cancel"],_=>["ok"]
    };
    internal string Dismiss => Options[^1];
    internal string Resolve(string action) => Options.Contains(action) ? action : Dismiss;
}

internal sealed class NoticeSheet(Notice message,FormColors colors,bool extension = false) : TransferForm(message.Title,colors)
{
    internal override bool Resizable => false;
    internal int DesiredHeight { get; private set; }=384;
    internal override void Draw(FormSurface s,double w,double h)
    {
        string symbol=message.Icon switch {NoticeIcon.None=>"",NoticeIcon.Question=>"?",NoticeIcon.Information=>"ⓘ",_=>"!"};
        double x=symbol==""?18:50;
        if(symbol!="") s.Label("symbol",new(18,18,30,30),symbol,20,Colors.Text);
        double height=s.Height(message.Text,w-x-24);
        DesiredHeight=84+Math.Clamp((int)height,26,300);
        Content.Draw(s,new(x,18,w-x-18,h-84),height,message.Title,first=>
            s.Label("message",new(0,-first,w-x-24,height),message.Text,wrap:true,status:true));
        var options=message.Options;
        double step=extension ? 126 : 84;
        for(int i=0;i<options.Length;i++)
            s.Button(options[i],new(w-10-(options.Length-i)*step,h-48,step-8,30),
                extension ? (options[i]=="yes" ? "Разрешить" : "Отклонить") :
                options[i] switch {"yes"=>"Да","no"=>"Нет","cancel"=>"Отмена",_=>"OK"});
    }
}

internal enum FindingLevel { Error, Warning, Information }
internal sealed record ReviewFinding(FindingLevel Level,string Code,string Location,string Message);
internal sealed class ReleaseSheet(ReviewFinding[] findings,FormColors colors) : TransferForm("Проверка перед сборкой",colors)
{
    private readonly ReviewFinding[] rows=findings.OrderBy(row=>row.Level).ToArray();
    internal bool CanBuild { get; } = findings.All(f=>f.Level!=FindingLevel.Error);
    internal override void Invoke(string action)
    {
        if(action!="continue" || CanBuild) base.Invoke(action);
    }
    internal override void Draw(FormSurface s,double w,double h)
    {
        int Count(FindingLevel level)=>rows.Count(row=>row.Level==level);
        string summary=$"Ошибок: {Count(FindingLevel.Error)}, предупреждений: {Count(FindingLevel.Warning)}, сообщений: {Count(FindingLevel.Information)}";
        double sh=s.Height(summary,w-32,17);
        s.Label("summary",new(16,16,w-32,sh),summary,17,wrap:true);
        s.Label("status",new(16,20+sh,w-32,26),CanBuild?"Исправьте предупреждения или продолжите сборку.":
            "Исправьте ошибки проекта, чтобы собрать релиз.",14,Colors.Muted,status:true);
        UiRect area=new(16,56+sh,w-32,h-114-sh);
        s.Box("background",area,Colors.Surface,Colors.Border);
        bool light=((Colors.Surface>>16)&255)*.2126+((Colors.Surface>>8)&255)*.7152+(Colors.Surface&255)*.0722>140;
        double width=area.Width-22;
        double y=0;
        var lines=new List<(double Top,double Height,string Text,uint Ink)>();
        void Line(string text,uint ink)
        {
            double height=s.Height(text,width);
            lines.Add((y,height,text,ink));
            y+=height;
        }
        foreach(var row in rows)
        {
            y+=6;
            var (title,color)=row.Level switch
            {
                FindingLevel.Error=>("Ошибка",light?0xffaa2735:0xffed6b78),
                FindingLevel.Warning=>("Предупреждение",light?0xff805600:0xfff0c459),
                _=>("Сообщение",light?0xff1a56a6:0xff6baef5)
            };
            Line(title+" · "+row.Code,color);
            Line(row.Location,Colors.Muted);
            Line(row.Message,Colors.Text);
            y+=6;
        }
        Content.Draw(s,area,y,"Диагностика проекта",first=>
        {
            for(int i=0;i<lines.Count;i++)
            {
                var line=lines[i];
                if(line.Top>first+area.Height) break;
                if(line.Top+line.Height>first)
                    s.Label("line/"+i,new(8,line.Top-first,width,line.Height),line.Text,14,line.Ink,true);
            }
        });
        double x=(w-432)/2;
        s.Button("cancel",new(x,h-46,146,30),"Отменить релиз");
        s.Button("continue",new(x+154,h-46,278,30),"Проигнорировать и собрать релиз",CanBuild);
    }
}
