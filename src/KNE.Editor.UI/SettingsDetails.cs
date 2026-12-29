// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed partial class SettingsSheet
{
    internal bool NativeGraphics { get; set; }
    internal string Backend { get; set; } = "";

    private void Design(FormSurface s)
    {
        var a = new Column(this,s,0,462,0);
        a.Card("projects","Проекты",268);
        a.Path("editor","Выбрать…");
        a.Hint("Укажите .exe. Пустое поле — стандартный Блокнот.");
        a.Path("storage","Выбрать…");
        a.Hint("Проекты создаются и обнаруживаются непосредственно в этой папке.");
        a.Card("graphics","Рендер",540);
        a.Field("graphicsApi");
        a.Field("vsync");
        a.Field("fps");
        a.Field("msaa");
        a.Field("limit");
        a.Field("cache",false);
        a.Hint(NativeGraphics?"Кэш хранит подготовленные ресурсы Skia. Лимит не включает активные изображения и память драйвера. MSAA недоступно.":"Кэш хранит подготовленные ресурсы. Лимит не включает активные изображения и память драйвера. API готовит графику один раз; движение выполняет композитор WPF.");
        a.Hint(Backend);
        s.Button("clearCache",new(18,740,156,38),"Удалить весь кэш",Available("clearCache"));
        s.Field(fields["motion"],new(185,735,260,55));
        var b = new Column(this,s,480,820,0);
        b.Card("design","Дизайн KNE",820);
        b.Pair("name","theme");
        b.Pair("welcome","files");
        s.Label("access",new(498,198,780,27),"Доступность блоков",17);
        s.Label("description",new(498,230,780,52),"Миниатюры показывают различия восприятия. Режим меняет палитру категорий и добавляет значки; оформление игры остаётся прежним.",14,Colors.Muted,true);
        var selected = Field<ChoiceValue>("mode");
        for (int i=0;i<modes.Length;i++)
        {
            var mode = modes[i];
            int index = i;
            double x = 498+(i%3)*262, y = 282+(i/3)*198;
            s.Button("mode/"+mode.Id,new(x,y,254,190),"",selected.Enabled,selected:i==selected.Index,
                name:mode.Title+" · "+mode.Description,command:() => { selected.Index = index; Changed("mode"); });
            s.Box("vision/"+mode.Id,new(x+17,y+14,220,84),0xff1b1d27);
            string[] labels = ["Реплика","Условие","Фон"];
            string[] symbols = ["speech","fork","image"];
            for (int j=0;j<mode.Samples.Length;j++)
            {
                var sample = mode.Samples[j];
                double left = x+24+j*70;
                s.Box($"sample/{i}/{j}",new(left,y+26,64,58),sample.Color);
                if (sample.Badges) s.Icon($"sign/{i}/{j}",new(left+24,y+32,16,16),symbols[j],sample.Ink);
                s.Label($"caption/{i}/{j}",new(left+6,y+(sample.Badges?53:43),56,18),labels[j],11,sample.Ink);
            }
            s.Label("title/"+i,new(x+10,y+111,234,25),mode.Title);
            s.Label("description/"+i,new(x+10,y+139,234,42),mode.Description,11,Colors.Muted,true);
        }
        s.Field(fields["grid"],new(498,687,354,36));
        s.Label("names",new(865,693,187,27),"Длинные имена в дереве");
        s.Field(fields["long"],new(1054,687,226,36));
        s.Field(fields["colors"],new(498,762,280,35));
        foreach (var (key,x) in new[] { ("size",791),("corner",1040) })
        {
            s.Label("label/"+key,new(x,733,238,25),fields[key].Name);
            s.Field(fields[key],new(x,762,238,35));
        }
    }

    private int firstPlugin,pluginPage,detailOffset,detailMaximum;
    private double pluginDivider;

    private void RevealPlugin(string key)
    {
        if (key.StartsWith("plugin/") && int.TryParse(key.AsSpan(7),out int i))
            firstPlugin = Math.Clamp(firstPlugin,i-pluginPage+1,i);
    }
    private void ScrollPlugins(string key,int first)
    {
        if (key == "plugins") firstPlugin = first;
        else detailOffset = Math.Clamp(first,0,detailMaximum);
    }
    private void WheelPlugins(double x,int steps)
    {
        if (x < pluginDivider) firstPlugin -= steps*3;
        else ScrollPlugins("details",detailOffset-steps*58);
    }

    private void DrawPlugins(FormSurface s,double left,double width,double bottom)
    {
        var data = Plugins!;
        double w = (width-18)/2.25, x = left+18, top = 74, height = bottom-90;
        double right = pluginDivider = left+w+18;
        double span = width-w-54;
        bool selected = data.Selected >= 0;
        s.Box("pluginBox",new(left,top,w,height),Colors.Surface,Colors.Border);
        s.Label("heading/plugins",new(x,top+16,w-36,34),"Плагины",21);
        s.Button("addPlugin",new(x,top+58,108,36),"Добавить…",Available("addPlugin"));
        s.Button("createPlugin",new(x+116,top+58,106,36),"Создать…",Available("createPlugin"));
        s.Button("removePlugin",new(x+230,top+58,170,36),"Убрать из списка",selected);
        s.Label("pluginStatus",new(x,top+104,w-36,46),data.Status,wrap:true,status:true);
        s.Label("hint",new(x,top+151,w-36,51),"C# и Lua. Изменения применяются после сохранения настроек. Удаление из списка оставляет файл на диске.",12,Colors.Muted,true);
        pluginPage = Math.Max(1,(int)((height-218)/76));
        firstPlugin = Math.Clamp(firstPlugin,0,Math.Max(0,data.Rows.Length-pluginPage));
        s.Group("plugins",new(x,top+202,w-36,height-218),() =>
        {
            for (int i=firstPlugin;i<Math.Min(data.Rows.Length,firstPlugin+pluginPage);i++)
            {
                var row = data.Rows[i];
                double y = (i-firstPlugin)*76;
                string id = "plugin/"+i;
                s.Button(id,new(0,y,w-36,74),"",selected:data.Selected == i,
                    name:row.Name+" · "+row.Status+" · "+row.Path+" · "+row.Summary,role:"row",
                    command:() => { detailOffset = 0; command(id); });
                s.Box("dot/"+i,new(8,y+9,8,8),row.Color);
                s.Label("name/"+i,new(22,y+3,w-207,22),row.Name);
                s.Label("status/"+i,new(w-183,y+4,140,21),row.Status,11,Colors.Muted);
                s.Label("path/"+i,new(22,y+27,w-68,20),s.Fit(row.Path,w-68,11),11,Colors.Muted);
                s.Label("info/"+i,new(22,y+49,w-68,20),s.Fit(row.Summary,w-68,11),11,Colors.Muted);
            }
        },new(firstPlugin,pluginPage,data.Rows.Length),"Плагины");
        s.Box("detailsBox",new(right,top,span+36,height),Colors.Surface,Colors.Border);
        right += 18;
        int available = (int)height-128;
        var lines = data.Details.Where(p=>p.Value.Length>0 || p.Title.Length>0)
            .Select(p=>(p.Title,p.Value,Height:(int)s.Height(p.Value,span)+12)).ToArray();
        int total = lines.Sum(l=>l.Height+26)+44;
        detailMaximum = Math.Max(0,total-available);
        detailOffset = Math.Min(detailOffset,detailMaximum);
        s.Group("details",new(right,top+18,span,available),() =>
        {
            s.Label("name",new(0,-detailOffset,span,40),data.Name,19);
            int y = 44-detailOffset;
            for (int i=0;i<lines.Length;i++)
            {
                var line = lines[i];
                s.Label("label/"+i,new(0,y,span,25),line.Title);
                s.Label("value/"+i,new(0,y+26,span,line.Height),line.Value,wrap:true);
                y += line.Height+26;
            }
        },new(detailOffset,available,Math.Max(total,available)),"Сведения о плагине");
        double last = bottom-68;
        s.Button("source",new(right,last-40,307,34),"Открыть во внешнем редакторе",data.Open);
        s.Button("reload",new(right+315,last-40,163,34),"Перезагрузить",data.Reload);
        s.Button("test",new(right,last,155,34),"Тестировать",data.Test);
        s.Button("toggle",new(right+163,last,150,34),data.Toggle,selected);
        s.Button("removeCard",new(right+321,last,115,34),"Удалить",selected);
        double start = left+width-792;
        s.Label("global",new(start,bottom+10,190,25),"Глобальные настройки");
        var sandbox = Field<ChoiceValue>("sandbox");
        for (int i=0;i<sandbox.Options.Length;i++)
        {
            int index = i;
            s.Button("sandbox/"+i,new(start+184+i*142,bottom,140,40),sandbox.Options[i],sandbox.Enabled,
                selected:i == sandbox.Index,command:() => { sandbox.Index = index; Changed("sandbox"); });
        }
        s.Button("reloadAll",new(start+618,bottom,174,40),"Перезагрузить все",Available("reloadAll"));
    }
}
