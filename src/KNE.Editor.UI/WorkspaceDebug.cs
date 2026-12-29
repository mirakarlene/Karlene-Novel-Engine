// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed class DebugPage(string id,FormColors palette,string[] files,Action<string> execute) : FormSheet
{
    internal string Id => id;
    internal override FormColors Colors => palette;
    internal override string Title => "Remote Debug";
    internal ChoiceValue Files { get; }=new("debug-file","Сцена",files,0);
    internal ChoiceValue? Nodes { get; set; }
    internal TextValue Line { get; }=new("debug-line","Строка","1");
    internal string Status { get; set; }="Ожидание запуска игры и Lua worker…";
    internal string[] Points { get; set; }=[];
    internal int Selected { get; set; }=-1;
    internal CodeView Variables { get; private set; }=new(new("",true)){Plain=true};
    internal void Update(string json)
    {
        if (Variables.Value!=json) Variables=new(new(json,true)){Plain=true};
    }
    private int first,page;
    internal override void Invoke(string action)=>execute(action);
    internal override void Changed(string key) { if (key=="debug-file") execute(key); }
    internal override void Scroll(string key,int offset)
    {
        if (key=="debug-list") first=Math.Clamp(offset,0,Math.Max(0,Points.Length-page));
    }
    internal override bool Wheel(double x,double y,int steps)
    {
        if (Variables.Bounds.Contains(x,y)) Variables.Scroll(-3*steps);
        else Scroll("debug-list",first-steps*3);
        return true;
    }

    internal override void Draw(FormSurface s,double w,double h)
    {
        double x=12;
        foreach (var (cmd,title) in new[]{("pause","Пауза"),("continue","Продолжить"),("step","Шаг"),("source","Открыть место остановки")})
        {
            double width=s.Measure(title)+24;
            s.Button("debug-"+cmd,new(x,12,width,34),title);
            x+=width+8;
        }
        s.Label("debug-status",new(12,54,w-24,42),Status,wrap:true,status:true);
        s.Label("debug-label",new(12,96,w-24,24),"Точки останова · строки .krl / блоки .knegraph");
        double target=Nodes==null ? 72 : Math.Min(340,w*.29);
        double file=Math.Min(380,w-target-344);
        s.Field(Files,new(12,122,file,34));
        s.Field((FormValue?)Nodes ?? Line,new(20+file,122,target,34));
        s.Button("debug-add",new(28+file+target,122,103,34),"Добавить");
        s.Button("debug-remove",new(139+file+target,122,188,34),"Удалить выбранную",Selected>=0 && Selected<Points.Length);
        page=Math.Clamp((int)((h-306)/26),3,6);
        first=Math.Clamp(first,0,Math.Max(0,Points.Length-page));
        double y=164;
        s.Group("debug-list",new(12,y,w-24,page*26),()=>
        {
            for(int i=first;i<Math.Min(Points.Length,first+page);i++)
            {
                int row=i;
                s.Button("debug-point/"+i,new(0,(i-first)*26,w-24,26),s.Fit(Points[i],w-42),
                    selected:i==Selected,name:Points[i],command:()=>Selected=row);
            }
        },new(first,page,Points.Length),"Точки останова");
        y+=page*26+7;
        s.Label("debug-hint",new(12,y,w-24,48),"Игра останавливается перед первой исполняемой строкой или блоком. «Шаг» выполняет до следующей строки / блока. Ответы и переход к следующей реплике выбираются в окне игры. Список точек действует в текущем сеансе.",wrap:true,ink:Colors.Muted);
        y+=54;
        s.DebugVariables(Variables,new(12,y,w-24,h-y-12));
    }
}

internal sealed partial class FormSurface
{
    internal void DebugVariables(CodeView view,UiRect area)
    {
        order.Add("variables");
        view.Light=(Colors.Background & 0xff)>128;
        parts.Add(view.Build(metrics,"variables","Переменные",area,CodeFocused,false,disabled || popup!=null));
    }
}

internal sealed partial class BrowserPanel
{
    internal DebugPage? Debug { get; private set; }
    private FormSurface? debugControls;
    private UiRect debugArea;

    internal void PresentDebug(DebugPage page)
    {
        ShowFiles();
        Debug=page;
        debugControls=new(metrics);
        Layout();
        Focus("debug-pause");
    }

    private void DebugBody(DebugPage page,UiRect area)
    {
        debugArea=area;
        debugControls!.CodeFocused=InCode;
        var body=debugControls.Build(page,area.Width,area.Height,()=>Layout(),Running);
        parts.Add(Node("debug-body/"+page.Id,area,role:"group",children:[body]));
    }
}
