// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed partial class ProjectSheet(FormColors colors) : ParameterSheet(colors)
{
    internal override string Title => "Параметры проекта";
    internal bool MaintenanceAvailable { get; set; }=true;
    internal bool Recording { get; set; }
    internal bool Danger { get; set; }
    internal int Remaining { get; set; }
    internal string TestHint { get; set; } = "";
    internal string BuildHint { get; set; } = "";
    internal string ReleaseHint { get; set; } = "";

    protected override void Content(FormSurface s,double width,double bottom)
    {
        switch (Page)
        {
            case 0: Runtime(s,width); break;
            case 1: Storage(s,width); break;
            case 2: Build(s,width); break;
            case 3: Metadata(s,width,bottom); break;
        }
    }

    private void Runtime(FormSurface s,double width)
    {
        double w=width-24, span=(w-36)/2, left=24,right=left+span+12;
        bool custom=Value("resolution")=="custom";
        Card(s,"graphics","Графика",12,10,w,custom?208:180);
        Row(s,"api",left,40,span);
        Row(s,"fpsLimit",left,68,span);
        Row(s,"msaa",left,96,span);
        Row(s,"texture",left,124,span);
        Row(s,"resolution",right,40,span);
        if (custom)
        {
            Row(s,"width",right,68,129,.52);
            Row(s,"height",right+145,68,129,.52);
        }
        double y=custom ? 96 : 68;
        Row(s,"palette",right,y,span);
        Row(s,"proxy",right,y+28,span);
        Row(s,"backend",right,y+56,span);
        Field(s,"vsync",left,y+88,span);
        Field(s,"default_animations_off",right,y+88,span);

        y+=126;
        Card(s,"performance","Производительность",12,y,w,139);
        double unit=(w-48)/10;
        Row(s,"cache",left,y+30,3*unit);
        Row(s,"preloadCount",left,y+60,3*unit);
        double x=left+3*unit+12;
        Row(s,"buffer",x,y+30,4*unit,.38);
        Row(s,"audio",x,y+60,4*unit,.38);
        x+=4*unit+12;
        s.Label("label/tasks",new(x,y+30,3*unit,22),Fields["tasks"].Name,12);
        Field(s,"tasks",x,y+52,3*unit);
        double third=(w-48)/3;
        Field(s,"limitCache",left,y+96,third,38);
        Field(s,"unload",left+third+12,y+96,third,38);
        Field(s,"preload",left+2*third+24,y+96,third,38);

        y+=143;
        Card(s,"console","Консоль",12,y,w,62);
        Row(s,"console",left,y+30,span,.5);
        s.Label("label/shortcut",new(right,y+33,span/2,24),"Клавиша или сочетание",12);
        double button=Recording?115:88;
        Field(s,"shortcut",right+span/2,y+30,span/2-button-5);
        s.CompactButton("record",new(right+span-button,y+30,button,24),Recording?"Отменить запись":"Назначить…");

        y+=66;
        Card(s,"menu","Главное меню",12,y,w,103);
        Transition("start",left);
        Transition("return",right);
        Row(s,"priority",left,y+74,span,.33);
        Field(s,"project_loading_notice",right,y+75,span);
        void Transition(string id,double at)
        {
            s.Label("label/"+id,new(at,y+27,span,18),Fields[id].Name,12);
            bool time=Value(id)!="none", direction=Value(id) is "slide" or "slideaway" or "iris" or "wipe";
            double field=span-(time?55:0)-(direction?113:0);
            Field(s,id,at,y+45,field);
            if (direction) Field(s,id+"Dir",at+field+5,y+45,108);
            if (time) Field(s,id+"Time",at+span-50,y+45,50);
        }
    }

    private void Storage(FormSurface s,double width)
    {
        double w=width-24, span=(w-36)/2, left=24,right=left+span+12;
        Card(s,"storage","Сохранения",12,10,w,229);
        PathRow(s,"savesPath",left,41,span);
        s.Label("hint",new(left,68,span,33),"Относительный путь считается от проекта. При смене папки существующие сохранения не переносятся.",10,Colors.Muted,true);
        Row(s,"persistent",left,103,span);
        Row(s,"unavailable",left,142,span);
        Row(s,"rollback",right,42,span,.66);
        Row(s,"interval",right,82,span);
        Row(s,"actions",right,112,span);
        s.Label("musicLabel",new(right,142,span,36),Fields["music"].Name,12,wrap:true);
        PathRow(s,"music",right,177,span);
        Field(s,"autosave",left,207,span);

        Card(s,"diagnostics","Отладка и Диагностика",12,246,w,Danger?298:205);
        Row(s,"corner",left,278,w-24);
        string[] ids=["fps","stats","loading","debug","drag_diagnostics","shader_diagnostics",
            "render_diagnostics","scene_diagnostics","disable_release_startup_log"];
        for (int i=0;i<ids.Length;i++)
            Field(s,ids[i],i%2==0?left:right,305+i/2*20,span,19);
        s.CompactButton("reportsDelete",new(left,406,196,22),"Удалить отчёты об ошибках",enabled:MaintenanceAvailable);
        s.CompactButton("clear",new(right,406,246,22),"Очистить глобальные переменные",enabled:MaintenanceAvailable);
        s.CompactButton("danger",new(left,430,131,21),Danger?"  ↑  Danger Zone":"  ↓  Danger Zone",enabled:MaintenanceAvailable,ink:0xffe26e6e);
        if (!Danger) return;
        s.Label("warning",new(left,456,w-24,32),"Удаление проекта удаляет все файлы его папки и несохранённые изменения. Отмена или сворачивание этого раздела сбрасывает счётчик.",11,0xffe26e6e,true);
        s.CompactButton("reset",new(left,489,173,24),"Удалить все сохранения",fill:0xff8b0000,ink:0xffffffff);
        s.CompactButton("delete",new(left+181,489,130,24),"Удалить проект",fill:0xff8b0000,ink:0xffffffff);
        if (Remaining>0) s.Label("count",new(left,517,span,22),"Осталось нажатий: "+Remaining,12,0xffe26e6e,status:true);
    }
}
