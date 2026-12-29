// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed class HelpSheet(string version,string repository,FormColors colors) : TransferForm("Помощь",colors)
{
    internal override bool Resizable => false;
    internal bool TutorialsAvailable { get; init; }=true;
    internal bool GuideAvailable { get; init; }=true;
    internal bool About { get; private set; }
    internal int DesiredHeight { get; private set; }=118;
    internal override void Invoke(string action)
    {
        if(action is "about" or "back")
        {
            About=action=="about";
            NextFocus=About?"back":"about";
        }
        else base.Invoke(action);
    }

    internal override void Draw(FormSurface s,double w,double h)
    {
        if(!About)
        {
            DesiredHeight=118;
            void Tile(int index,string key,string title)
            {
                double x=(w-476)/2+index*164;
                s.Button(key,new(x,20,148,78),"",enabled:key switch {"tutorials"=>TutorialsAvailable,"guide"=>GuideAvailable,_=>true},name:title);
                s.Icon(key+"/icon",new(x+60,28,28,28),key,Colors.Text);
                Center(s,key+"/title",new(x,63,148,25),title);
            }
            Tile(0,"guide","Документация");
            Tile(1,"tutorials","Туториалы");
            Tile(2,"about","О программе");
            return;
        }

        s.Icon("logo",new(w/2-36,14,72,72),"kneLogo",Colors.Text,"Логотип Karlene Novel Engine");
        Center(s,"title",new(14,96,w-28,28),"Karlene Novel Engine",20);
        string label="Версия "+version;
        double height=Math.Max(20,s.Height(label,w-28));
        if(s.Measure(label)<=w-28) Center(s,"version",new(14,128,w-28,height),label);
        else s.Label("version",new(14,128,w-28,height),label,wrap:true);
        double y=138+height;
        Center(s,"author",new(14,y,w-28,22),"Творческая группа Lidara InDev");
        Center(s,"license",new(14,y+26,w-28,22),"GNU GPL v3 с Runtime Library Exception");
        string link=repository.Replace("https://","");
        double width=s.Measure(link)+4;
        s.Link("repository",new((w-width)/2,y+56,width,24),link);
        s.Button("back",new(w/2-50,y+94,100,32),"Назад");
        DesiredHeight=(int)Math.Ceiling(y+140);
    }
}

internal sealed record Lesson(string Title,string Level,uint Color,string Name,string Duration,string Status,
    bool Available,bool Completed,string Description,(string Title,uint Color)[] Sections,(string Title,FileTile Tile)[] Files);

// Selection and the guide toggle belong to the editor session. Choosing a
// different representation keeps the introductory lesson open, as in WPF.
internal sealed class TutorialsSheet(Lesson[] code,Lesson[] graph,FormColors colors) : CommandForm("Туториалы",colors)
{
    internal override FormColors Colors => CurrentColors ?? base.Colors;
    internal FormColors? CurrentColors { get; set; }
    internal bool Graph { get; private set; }
    internal bool Mira { get; private set; }
    internal Lesson? Selected { get; private set; }
    private Lesson[] Lessons => Graph?graph:code;
    internal override void Invoke(string action)
    {
        switch(action)
        {
            case "code" or "graph":
                Graph=action=="graph";
                if(Selected!=null) Selected=Lessons[0];
                break;
            case "mira": Mira=!Mira; break;
            case "start" when Selected==null: break;
            default:
                if(action.StartsWith("topic/"))
                {
                    if(int.TryParse(action.AsSpan(6),out int i) && (uint)i<Lessons.Length && Lessons[i].Available)
                        Selected=Lessons[i];
                }
                else base.Invoke(action);
                break;
        }
    }

    internal override void Draw(FormSurface s,double w,double h)
    {
        double width=Math.Min(1300,w-48),left=(w-width)/2,col=Math.Max(278,(width-1)*.27);
        s.Button("home",new(left+width-165,28,165,36),"На главный экран");
        s.Label("title",new(left,28,300,42),Title,28);
        s.Box("divider",new(left+col,90,1,h-118),Colors.Border);
        s.Box("mode",new(left,90,266,38),Colors.Surface,Colors.Border);
        s.Group("modes",new(left,90,266,38),()=>
        {
            Mode("code","Традиционный код",3,134,!Graph);
            Mode("graph","Визуальные ноды",137,126,Graph);
        },name:"Режим туториала",role:"list");
        void Mode(string key,string label,double x,double length,bool active)
        {
            s.Button(key,new(x,3,length,32),"",selected:active,name:label,role:"radio");
            Center(s,key+"/label",new(x,10,length,24),label,13);
        }
        if(Selected is {} selected)
        {
            double y=146;
            void Line(string id,string text,int size,double gap,uint? ink=null)
            {
                double height=s.Height(text,col-12,size);
                s.Label(id,new(left,y,col-12,height),text,size,ink,true);
                y+=height+gap;
            }
            Line("name",selected.Title,22,12);
            Line("groups","Разделы блоков в схемах",14,6);
            foreach(var section in selected.Sections) Line("section/"+section.Title,section.Title,16,10,section.Color);
            Line("description",selected.Description,14,12);
            s.ToggleGuide(left,y,col-12,Mira);
            s.Button("start",new(left,y+40,94,34),"Начать");
        }

        double cell=(width-col-13)/2;
        for(int i=0;i<Lessons.Length;i++)
        {
            var item=Lessons[i];
            double x=left+col+19+i%2*cell,y=90+i/2*146;
            string id="topic/"+i;
            uint ink=item.Available?Colors.Text:Colors.Muted;
            s.Button(id,new(x,y,cell-6,138),"",item.Available,name:item.Name);
            x+=18;
            s.Label(id+"/title",new(x,y+12,cell-42,24),item.Title,15,ink);
            double badge=s.Measure(item.Level,13)+14;
            s.Box(id+"/badge",new(x,y+37,badge,23),Colors.Surface,item.Color);
            s.Label(id+"/level",new(x+7,y+40,badge-8,20),item.Level,13,ink);
            double cursor=x;
            foreach(var file in item.Files)
            {
                string key=id+"/"+file.Title;
                s.Group(key,new(cursor,y+64,32,32),()=>file.Tile.Draw(s,key,0,0),scale:17d/32);
                s.Label(key+"/text",new(cursor+20,y+63,110,21),file.Title,14,Colors.Muted);
                cursor+=s.Measure(file.Title)+28;
            }
            s.Label(id+"/duration",new(x,y+85,cell-42,21),item.Duration,14,Colors.Muted);
            s.Label(id+"/status",new(x,y+109,cell-42,22),item.Status,14,item.Completed?0xff2e8b57:Colors.Muted);
        }
    }
}

internal sealed partial class FormSurface
{
    internal void Link(string key,UiRect area,string text)
    {
        order.Add(key);
        if(!disabled) actions[key]=()=>sheet.Invoke(key);
        parts.Add(Make(key,area,new("link",text,Disabled:disabled,Action:"invoke"),text));
        Box(key+"/line",new(area.X,area.Y+19,area.Width,1),Colors.Text);
    }

    internal bool PointerGuide { get; set; }
    internal void ToggleGuide(double x,double y,double width,bool value)
    {
        const string title="Отображать Миру как гида";
        order.Add("mira");
        if(!disabled) actions["mira"]=()=>sheet.Invoke("mira");
        parts.Add(Make("mira",new(x,y,width,28),new("checkbox",title,Selected:value,Disabled:disabled,Action:"invoke"),
            focusOutline:!PointerGuide));
        Icon("track",new(x+3,y+5,34,18),"switch",value?Colors.Accent:Colors.Muted);
        Icon("knob",new(x+(value?22:6),y+8,12,12),"knob",Colors.Text);
        Label("miraLabel",new(x+45,y+4,width-45,24),title);
    }
}
