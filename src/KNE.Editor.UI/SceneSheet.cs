// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed class SceneSheet(FormColors colors) : ParameterSheet(colors)
{
    internal override string Title => "Параметры сцены";
    internal string Metrics { get; set; } = "";

    protected override void Content(FormSurface s,double width,double bottom)
    {
        double w=(width-44)/2, left=27,right=27+w+12, span=w-22;
        s.Label("label/scene",new(16,14,width-32,20),Fields["scene"].Name,12);
        Field(s,"scene",16,36,width-32,30);
        if (Page==3)
        {
            s.Label("json",new(16,79,width-32,21),Fields["state"].Name,12);
            s.Label("hint",new(16,101,width-32,36),"Указанные ключи state заменяются при новом call/goto; остальные сохраняются. Возврат из call не применяет JSON повторно.",11,Colors.Muted,true);
            Field(s,"state",16,138,width-32,bottom-138);
            return;
        }
        void Cards(string a,string b,double h)
        {
            Card(s,"left",a,16,78,w,h,18);
            Card(s,"right",b,16+w+12,78,w,h,18);
        }
        void Hint(string key,string text,double x,double y,double h) =>
            s.Label(key,new(x,y,span,h),text,11,Colors.Muted,true);
        if (Page==0)
        {
            Cards("Основное","Графика",238);
            Row(s,"name",left,115,span);
            Row(s,"function",left,144,span);
            Hint("note","main() остаётся точкой запуска. Статические ссылки обновляются при сохранении; пути файлов остаются прежними. Вычисляемые имена требуют проверки в коде.",left,172,54);
            Field(s,"inherit",left,226,span);
            Row(s,"width",left,250,span);
            Row(s,"height",left,278,span);
            Row(s,"quality",right,115,span);
            Field(s,"post",right,145,span);
            Field(s,"hide",right,169,span);
            Hint("metrics",Metrics,right,201,105);
        }
        else if (Page==1)
        {
            Cards("Музыка","Переходы",347);
            double split=span*.43;
            s.Label("label/music",new(left,115,split-5,36),Fields["music"].Name,12,wrap:true);
            PathRow(s,"music",left+split,118,span-split);
            Field(s,"loop",left,154,span);
            Field(s,"defaultVolume",left,178,span);
            s.Label("label/volume",new(left,205,split,22),"Громкость (0–100%)",12);
            Field(s,"volume",left+split,202,span-split-46);
            s.Label("level",new(right-76,205,43,22),Get<SliderValue>("volume").Value+"%",12);
            Field(s,"stop",left,230,span);
            Hint("note","Пустой файл сохраняет текущий трек. 100% сохраняет громкость игрока; 0% отключает звук музыки этой сцены.",left,259,92);
            double y=Transition("entry","При входе",115);
            y=Transition("exit","При выходе",y+5);
            Hint("effect","Fade: затемнение при выходе, проявление из чёрного при входе. Dissolve смешивает кадры. Свой эффект получает снимок и время от 0 до 1. Переходы не зависят от выключения вспышек и тряски.",right,y+3,420-y);
            double Transition(string id,string label,double top)
            {
                double x=right+split, field=span-split;
                Field(s,id,x,top,field);
                double next=top+28;
                if (Value(id)=="custom") { Field(s,id+"Shader",x,next,field); next+=28; }
                s.Label("time/"+id,new(x,next,field,19),"Длительность (секунды)",12);
                Field(s,id+"Time",x,next+19,field-27);
                s.Presets(Get<ChoiceValue>(id+"Duration"),new(x+field-26,next+19,26,24),
                    "Длительность · "+label,Fields[id+"Time"].Enabled);
                s.Label("label/"+id,new(right,(top+next+25)/2,split,21),label,12);
                return next+46;
            }
        }
        else
        {
            Cards("Сохранения","Состояние и выполнение",212);
            Field(s,"saves",left,115,span);
            Field(s,"autosave",left,139,span);
            Field(s,"checkpoint",left,163,span);
            Hint("note","Запрет сохранений запрещает любую запись, но не загрузку. Отдельная точка входа создаётся на первой реплике, выборе или ожидании даже при отключённом автосохранении.",left,192,90);
            Field(s,"limit",right,115,span);
            s.Label("label/depth",new(right,142,span,34),Fields["depth"].Name,12,wrap:true);
            Field(s,"depth",right,177,span);
            Field(s,"triggers",right,207,span,44);
        }
    }
}
