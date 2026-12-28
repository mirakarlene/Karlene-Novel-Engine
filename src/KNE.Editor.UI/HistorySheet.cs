// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed record SavedVersion(string Label,string[] Files);

internal sealed class HistorySheet : FormSheet
{
    private readonly SavedVersion[] versions;
    private readonly Action<string> command;
    private int page,firstVersion,firstFile;
    private double divider;
    internal int Selected { get; private set; } = -1;
    internal string Status { get; set; }
    internal override FormColors Colors { get; }
    internal override string Title { get; }

    internal HistorySheet(string project,SavedVersion[] versions,FormColors colors,Action<string> command)
    {
        Title = "История автосохранения · "+project;
        Colors = colors;
        this.versions = versions;
        this.command = command;
        Status = versions.Length == 0 ? "История пока пуста. Версии появятся после автосохранения открытых файлов." :
            "Выберите версию для просмотра файлов.";
    }

    private string[] Files => Selected < 0 ? [] : versions[Selected].Files;

    internal override void Invoke(string action) => command(action);

    internal override void Draw(FormSurface s,double width,double height)
    {
        s.Label("hint",new(18,18,width-36,46),"Версия содержит файлы, открытые во вкладках при автосохранении. Откат заменяет только перечисленные файлы.",wrap:true);
        double h = height-182;
        page = Math.Max(1,(int)(h/32));
        divider = 18+(width-36)/2.2;
        List(true,18,divider-32,versions.Length,ref firstVersion);
        List(false,divider,width-divider-18,Files.Length,ref firstFile);
        s.Label("status",new(18,height-108,width-36,49),Status,wrap:true,status:true);
        s.Button("restore",new(18,height-54,258,36),"Откатить к выбранной версии",Selected>=0);
        s.Button("close",new(284,height-54,102,36),"Закрыть");

        void List(bool history,double x,double w,int count,ref int offset)
        {
            string key = history ? "versions" : "files";
            int first = offset = Math.Clamp(offset,0,Math.Max(0,count-page));
            s.Box("box/"+key,new(x,70,w,h),Colors.Surface,Colors.Border);
            s.Group(key,new(x,70,w,h),() =>
            {
                for (int i=first;i<Math.Min(count,first+page);i++)
                {
                    int index = i;
                    string value = history ? versions[i].Label : Files[i];
                    s.Button(key+"/"+i,new(0,(i-first)*32,w-8,32),s.Fit(value,w-24),name:value,
                        selected:history && i==Selected,role:"row",command:()=>
                        {
                            if (!history || Selected==index) return;
                            Selected = index;
                            firstFile = 0;
                            Status = "";
                        });
                }
                if (count>page) s.Box("thumb/"+key,new(w-6,first*h/count,5,page*h/count),Colors.Muted);
            },new(first,page,count),history ? "Версии" : "Файлы версии");
        }
    }

    internal override void Scroll(string key,int first)
    {
        if (key=="versions") firstVersion = first;
        else firstFile = first;
    }

    internal override bool Wheel(double x,double y,int steps)
    {
        if (x<divider) firstVersion -= steps*3;
        else firstFile -= steps*3;
        return true;
    }

    internal override bool Key(string? focused,UiKey key,bool shift)
    {
        if (key == UiKey.Escape) { command("close"); return true; }
        if (focused == null || !focused.Contains('/')) return false;
        string list = focused.Split('/')[0];
        bool history = list=="versions";
        int count = history ? versions.Length : Files.Length;
        if (count==0 || !int.TryParse(focused.AsSpan(list.Length+1),out int i)) return false;
        int next = key switch
        {
            UiKey.Down=>i+1,UiKey.Up=>i-1,UiKey.PageDown=>i+page,UiKey.PageUp=>i-page,
            UiKey.Home=>0,UiKey.End=>count-1,_=>i
        };
        if (next == i) return false;
        next = Math.Clamp(next,0,count-1);
        Scroll(list,Math.Clamp(history ? firstVersion : firstFile,next-page+1,next));
        if (history && Selected != next) { Selected = next; firstFile = 0; }
        NextFocus = list+"/"+next;
        return true;
    }
}

internal sealed class ConfirmRestoreSheet(FormColors colors,Action<string> result) : FormSheet
{
    internal override FormColors Colors => colors;
    internal override string Title => "Откат автосохранения";
    internal override void Invoke(string action) => result(action);
    internal override bool Key(string? focused,UiKey key,bool shift)
    {
        if (key!=UiKey.Escape) return false;
        result("no");
        return true;
    }

    internal override void Draw(FormSurface s,double width,double height)
    {
        s.Label("question",new(18,18,24,32),"?",20,Colors.Accent);
        s.Label("message",new(48,18,width-66,65),"Заменить файлы проекта выбранной версией? Текущие файлы останутся в истории перед откатом.",wrap:true);
        s.Button("yes",new(width-178,height-52,76,34),"Да");
        s.Button("no",new(width-94,height-52,76,34),"Нет");
    }
}
