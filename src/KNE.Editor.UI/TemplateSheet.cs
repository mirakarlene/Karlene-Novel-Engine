// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed record LicenseChoice(string Name,string Description,bool RequiresHolder);

internal sealed class TemplateSheet(FormColors colors,LicenseChoice[] licenses,Func<string,bool> validHolder)
    : CreationForm("Шаблоны",colors)
{
    internal readonly TextValue Holder=new("holder","Правообладатель проекта","");
    internal int License { get; private set; }=licenses.Length-1;
    internal bool Visual,Selected,Expanded;
    internal string ScriptDescription { get; init; }="скрипт диагностики";
    internal bool RequiresHolder => licenses[License].RequiresHolder;
    internal override string? Default => Selected && (!RequiresHolder || validHolder(Holder.Text.Trim())) ? "confirm" : null;
    internal int DesiredHeight => 478+(Expanded ? 222+(RequiresHolder?38:0) : 0);
    private int first,page,total;
    internal int Offset => first;

    internal void Revisit()
    {
        Selected=false;
        Expanded=License!=licenses.Length-1;
        first=0;
        NextFocus="empty";
    }

    internal override void Invoke(string action)
    {
        if (action=="empty") { Selected=true; if(Default!=null) NextFocus=Default; }
        else if (action=="advanced") Expanded=!Expanded;
        else if (action.StartsWith("license/")) License=int.Parse(action[8..]);
        else if (action!="confirm" || Default!=null) Send(action);
    }

    internal override void Scroll(string key,int start) => first=Math.Clamp(start,0,total-page);
    internal override bool Wheel(double x,double y,int steps) { Scroll("content",first-steps*44); return true; }
    internal override bool Key(string? focused,UiKey key,bool shift)
    {
        if(key is UiKey.PageUp or UiKey.PageDown)
        {
            Scroll("content",first+(key==UiKey.PageDown?page:-page));
            return true;
        }
        if(focused?.StartsWith("license/")==true && key is UiKey.Left or UiKey.Right or UiKey.Up or UiKey.Down)
        {
            int move=key switch { UiKey.Left=>-1,UiKey.Right=>1,UiKey.Up=>-3,_=>3 };
            License=Math.Clamp(int.Parse(focused[8..])+move,0,licenses.Length-1);
            NextFocus="license/"+License;
            Reveal(NextFocus);
            return true;
        }
        return base.Key(focused,key,shift);
    }

    // Only the body scrolls. A Tab into a previously clipped row must
    // reveal the entire card before assigning focus to its retained node.
    internal override void Reveal(string key)
    {
        int y=key switch
        {
            "empty"=>0,"advanced"=>378,"holder"=>634,
            _ when key.StartsWith("slot/")=>int.Parse(key[5..])/4*88,
            _ when key.StartsWith("license/")=>411+int.Parse(key[8..])/3*74,
            _=>-1
        };
        if (y<0) return;
        int height=key=="holder" || key=="advanced"?34:key.StartsWith("license/")?74:88;
        Scroll("content",Math.Clamp(first,y+height-page,y));
    }

    internal override void Draw(FormSurface s,double w,double h)
    {
        double x=(w-616)/2;
        page=(int)h-66;
        total=Math.Max(page,DesiredHeight-66);
        Scroll("content",first);
        s.Group("content",new(x,12,626,page),()=>
        {
            for(int i=0;i<8;i++)
            {
                double left=i%4*154+3,top=i/4*88+3-first;
                var box=new UiRect(left,top,148,82);
                if (i==0)
                {
                    s.Button("empty",box,"",selected:Selected,name:"Пустой шаблон");
                    s.Icon("blank",new(left+57,top+9,34,34),"file",Colors.Text);
                    Center(s,"blankName",new(left,top+49,148,26),"Пустой шаблон");
                }
                else
                {
                    s.Button("slot/"+i,box,"",name:"Шаблон в разработке "+(i+1));
                    Center(s,"dots/"+i,new(left,top+18,148,42),"…",26);
                }
            }
            s.Box("preview",new(3,247-first,610,120),Colors.Background,Colors.Border);
            if(Selected)
            {
                string scene=Visual?"main.knegraph":"main.krl";
                s.Label("description",new(4,182-first,608,64),$"Пустой шаблон создаёт системные папки, project.json, README.txt, стартовую сцену {scene} и {ScriptDescription} gamelogic.lua.",14,Colors.Muted,true);
                string[] files=["game","engine","plugins","saves","metadata","project.json","README.txt",scene,"gamelogic.lua"];
                for(int i=0;i<files.Length;i++)
                {
                    double left=8+i%5*120,top=253-first+i/5*54;
                    var (symbol,color)=i switch
                    {
                        <5=>("folder",0xffae7924u),5=>("json",0xff916219u),6=>("text",0xff53647bu),
                        7 when Visual=>("graph",0xff9d4fc0u),7=>("krl",0xff7a4acau),_=>("lua",0xff2856adu)
                    };
                    s.Icon("icon/"+i,new(left+44,top,32,32),symbol,color);
                    Center(s,"file/"+i,new(left,top+32,120,22),files[i],13);
                }
            }
            s.Button("advanced",new(3,378-first,194,30),"      Дополнительно",selected:Expanded,name:"Дополнительно");
            s.Icon("arrow",new(9,385-first,16,16),Expanded?"arrow":"right",Colors.Text);
            if(Expanded)
            {
                for(int i=0;i<licenses.Length;i++)
                {
                    var item=licenses[i];
                    double left=i%3*204+5,top=413+i/3*74-first;
                    s.Button("license/"+i,new(left,top,196,70),"",selected:i==License,name:item.Name+" · "+item.Description);
                    s.Icon("paper/"+i,new(left+6,top+7,20,20),"file",Colors.Text);
                    s.Label("title/"+i,new(left+31,top+4,161,22),item.Name,14);
                    s.Label("info/"+i,new(left+31,top+23,161,46),item.Description,11,Colors.Muted,true);
                }
                if(RequiresHolder)
                {
                    s.Label("holderLabel",new(8,642-first,258,26),"Правообладатель (обязательно)");
                    s.Field(Holder,new(267,635-first,340,32));
                }
            }
            if(total>page) s.Box("thumb",new(619,(double)first*page/total,4,(double)page*page/total),Colors.Muted);
        },new(first,page,total),"Шаблоны и лицензии");
        s.Button("cancel",new(x,h-45,88,30),"Отмена");
        s.Button("back",new(x+534,h-45,82,30),"Назад");
        s.Button("confirm",new(x+240,h-45,136,30),"Подтвердить",Default!=null);
    }
}
