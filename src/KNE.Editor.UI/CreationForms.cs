// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

// Commands describe navigation only. The session owner chooses when to
// create a directory, migrate data or open a document.
internal abstract class CommandForm(string title,FormColors colors) : FormSheet
{
    internal override string Title => title;
    internal override FormColors Colors => colors;
    internal Action<string> Send { get; set; } = _=>{};
    internal string Error { get; set; } = "";
    internal override void Invoke(string action) => Send(action);
    internal override void Changed(string key) => Error="";
    internal virtual string? Default => null;
    internal override bool Key(string? focused,UiKey key,bool shift)
    {
        if (key==UiKey.Escape) { Send("cancel"); return true; }
        if (key==UiKey.Enter && Default is {} accept && focused is null or "name" or "holder" or "width" or "height")
        { Invoke(accept); return true; }
        return false;
    }

    protected void Center(FormSurface s,string key,UiRect area,string text,int size=14,uint? ink=null)
    {
        double left=Math.Max(0,(area.Width-s.Measure(text,size))/2);
        s.Label(key,new(area.X+left,area.Y,area.Width-left,area.Height),text,size,ink);
    }
}

internal abstract class CreationForm(string title,FormColors colors) : CommandForm(title,colors);

internal sealed class CreationPrompt(string title,string message,string? initial,FormColors colors)
    : CreationForm(title,colors)
{
    internal TextValue? Input { get; }=initial==null ? null : new("name",message,initial);
    internal override string? Default => Input==null || !string.IsNullOrWhiteSpace(Input.Text) ? "ok" : null;
    internal override void Draw(FormSurface s,double w,double h)
    {
        s.Label("prompt",new(18,16,w-36,24),message);
        if (Input!=null) s.Field(Input,new(18,43,w-36,32));
        if (Error!="") s.Label("error",new(18,78,w-36,h-130),Error,12,wrap:true,status:true);
        s.Button("ok",new(w-(Input==null?94:178),h-48,76,30),"OK",Default!=null);
        if (Input!=null) s.Button("cancel",new(w-94,h-48,76,30),"Отмена");
    }
}

internal sealed class CompatibilitySheet(string title,string help,string issues,bool canMigrate,FormColors colors)
    : CreationForm(title,colors)
{
    private int first,page,total;
    internal int Offset => first;
    internal override void Scroll(string key,int start) => first=Math.Clamp(start,0,total-page);
    internal override bool Wheel(double x,double y,int steps) { Scroll("issues",first-steps*44); return true; }
    internal override bool Key(string? focused,UiKey key,bool shift)
    {
        if (key is UiKey.PageUp or UiKey.PageDown or UiKey.Home or UiKey.End)
        {
            Scroll("issues",key switch { UiKey.PageUp=>first-page,UiKey.PageDown=>first+page,UiKey.Home=>0,_=>total });
            return true;
        }
        return base.Key(focused,key,shift);
    }
    internal override void Draw(FormSurface s,double w,double h)
    {
        s.Label("title",new(24,22,w-48,36),Title,21);
        double height=s.Height(help,w-48);
        s.Label("help",new(24,64,w-48,height),help,wrap:true);
        double top=78+height;
        page=Math.Max(1,(int)(h-top-78));
        total=Math.Max(page,(int)s.Height(issues,w-56)+4);
        Scroll("issues",first);
        s.Group("issues",new(24,top,w-48,page),()=>
        {
            s.Label("details",new(0,-first,w-56,total),issues,wrap:true);
            if(total>page) s.Box("thumb",new(w-53,(double)first*page/total,4,Math.Max(3,(double)page*page/total)),Colors.Muted);
        },new(first,page,total),"Замечания");
        s.Button("migrate",new(w-488,h-66,156,38),"Миграция данных",canMigrate);
        s.Button("replace",new(w-322,h-66,190,38),"Создать новый проект");
        s.Button("cancel",new(w-122,h-66,94,38),"Отмена");
    }
}

internal sealed class AuthoringSheet(FormColors colors) : CreationForm("Способ работы над проектом",colors)
{
    internal bool Visual { get; set; }
    internal override string Default => "continue";
    internal override void Invoke(string action)
    {
        if (action is "code" or "visual") Visual=action=="visual";
        else Send(action);
    }
    internal override bool Key(string? focused,UiKey key,bool shift)
    {
        if (focused is "code" or "visual" && key is UiKey.Left or UiKey.Right or UiKey.Up or UiKey.Down)
        {
            Visual=!Visual;
            NextFocus=Visual?"visual":"code";
            return true;
        }
        return base.Key(focused,key,shift);
    }
    internal override void Draw(FormSurface s,double w,double h)
    {
        s.Label("title",new(24,22,w-48,35),"Как вы хотите создавать историю?",23);
        s.Label("hint",new(24,62,w-48,36),"Выбор определяет начальную main(). Другие сцены можно создавать обоими способами.",14,Colors.Muted,true);
        double column=(w-64)/2;
        Card("code","Традиционный · код","Пишите команды и условия на Lua/KRL. Стартовая функция будет в main.krl.",24,!Visual);
        Card("visual","Визуальный · блок-схемы","Соединяйте блоки диалога, выбора и действий. Готовая main() будет в main.knegraph.",40+column,Visual);
        s.Label("help",new(24,h-118,w-48,54),"Переходы: goto / «Перейти» продолжает историю в другой функции без возврата. call / «Вызвать» возвращается к следующему шагу после завершения вызванной функции.",14,Colors.Muted,true);
        s.Button("cancel",new(w-272,h-60,100,38),"Отмена");
        s.Button("continue",new(w-162,h-60,138,38),"Продолжить");
        void Card(string id,string name,string text,double x,bool selected)
        {
            s.Button(id,new(x,92,column,h-224),"",selected:selected,name:name);
            s.Label(id+"/title",new(x+15,106,column-30,30),name,18);
            double height=h-348;
            s.Box(id+"/bg",new(x+14,141,column-28,height),0xff211d31);
            if(id=="code")
            {
                string[] lines=["function main()","  background(\"forest.png\")","  d(\"Алиса\", \"Привет!\")","  call(chapter)","end"];
                for(int i=0;i<lines.Length;i++)
                    s.Label("line/"+i,new(x+26,141+height/2-58+i*23,column-52,23),lines[i],14,i is 1 or 2?0xffe5def6:0xffb59af5);
            }
            else
            {
                double scale=Math.Min(1,Math.Min((column-28)/320,height/190));
                s.Group("example",new(x+column/2-160*scale,141+(height-190*scale)/2,320,190),()=>
                {
                    s.Icon("links",new(0,0,320,190),"links",0xffbba8e4);
                    s.Box("begin",new(17,16,140,42),0xff604b9b);
                    Center(s,"main",new(17,27,140,24),"Начало · main",14,0xffffffff);
                    s.Box("dialog",new(137,96,166,44),0xff396b83);
                    Center(s,"who",new(137,98,166,20),"Диалог · Алиса",14,0xffffffff);
                    Center(s,"what",new(137,117,166,20),"«Привет!»",14,0xffd8edf7);
                    s.Box("end",new(17,159,140,30),0xff765442);
                    Center(s,"endText",new(17,164,140,24),"Конец",14,0xffffffff);
                    foreach(var (cx,cy) in new[]{(87,58),(207,96),(207,140),(87,159)})
                        s.Icon("port/"+cy,new(cx-5,cy-5,10,10),"port",0xffc5b7ff);
                },scale:scale);
            }
            s.Label(id+"/note",new(x+15,h-194,column-30,58),text,14,Colors.Muted,true);
        }
    }
}
