// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed record BlockSample(uint Color,uint Ink,bool Badges);
internal sealed record VisionMode(string Id,string Title,string Description,BlockSample[] Samples);
internal sealed record PluginRow(string Name,string Path,string Status,string Summary,uint Color);
internal sealed record PluginCard(PluginRow[] Rows,int Selected,string Status,string Name,
    (string Title,string Value)[] Details,bool Open,bool Reload,bool Test,string Toggle);

// Settings pages share the same draft. The host supplies the available options,
// application services and palette. A page transition only changes placement.
internal sealed partial class SettingsSheet(IReadOnlyDictionary<string,FormValue> values,VisionMode[] modes,
    Func<FormColors> palette,Action<string> command,Action<string> preview) : FormSheet
{
    private readonly IReadOnlyDictionary<string,FormValue> fields = values;
    private static readonly string[] Titles = ["Сохранение и горячие клавиши","Поведение и уведомления",
        "Проекты и Рендер","Плагины"];
    internal override FormColors Colors => palette();
    internal override string Title => "Настройки";
    internal Func<string,bool> Available { get; set; } = _=>true;
    internal int Page { get; private set; }
    internal string Status { get; set; } = "";
    internal PluginCard? Plugins { get; set; }
    internal T Field<T>(string key) where T:FormValue => (T)fields[key];
    private readonly Dictionary<string,(double Top,double Bottom)> positions = [];
    private readonly int[] offsets = new int[4];
    private double viewHeight,extent;

    internal void SelectPage(int page)
    {
        Page = Math.Clamp(page,0,Titles.Length-1);
        NextFocus = Page == 3 ? "previous" : "next";
    }

    internal override void Invoke(string action)
    {
        if (action == "next") SelectPage(Page+1);
        else if (action == "previous") SelectPage(Page-1);
        else command(action);
    }

    internal override void Changed(string key)
    {
        Status = "";
        preview(key);
    }

    internal override void Reveal(string key)
    {
        if (Page == 3) { RevealPlugin(key); return; }
        if (!positions.TryGetValue(key,out var p)) return;
        if (p.Top < offsets[Page]) offsets[Page] = (int)p.Top;
        else if (p.Bottom > offsets[Page]+viewHeight) offsets[Page] = (int)Math.Ceiling(p.Bottom-viewHeight);
    }

    internal override void Scroll(string key,int first)
    {
        if (Page == 3) ScrollPlugins(key,first);
        else offsets[Page] = Math.Clamp(first,0,(int)Math.Max(0,extent-viewHeight));
    }

    internal override bool Wheel(double x,double y,int steps)
    {
        if (Page == 3) WheelPlugins(x,steps);
        else Scroll("pages",offsets[Page]-steps*60);
        return true;
    }

    internal override void Draw(FormSurface s,double width,double height)
    {
        double w = Math.Min(1300,width-48), left = (width-w)/2;
        double foot = height-74;
        viewHeight = foot-90;
        positions.Clear();
        s.Box("background",new(0,0,width,height),Colors.Background);
        s.Label("heading",new(left,22,w-492,45),Title,28);
        string label = $"{Page+1} / 4 · {Titles[Page]}";
        double span = s.Measure(label)+28;
        s.Button("previous",new(left+w-span-88,24,44,36),"←",Page>0,name:"Предыдущая страница настроек");
        s.Label("page",new(left+w-span-30,31,span-14,26),label,status:true);
        s.Button("next",new(left+w-44,24,44,36),"→",Page<3,name:"Следующая страница настроек");
        if (Page == 3) DrawPlugins(s,left,w,foot);
        else if (Page == 2)
        {
            // Projects and render use a down-only 1300-DIP Viewbox in WPF.
            double scale = Math.Min(w/1300,Math.Min(1,viewHeight/820));
            s.Group("design",new((width-1300*scale)/2,74,1300,820),() => Design(s),scale:scale);
        }
        else
        {
            extent = Page == 0 ? 724 : 766;
            int scroll = offsets[Page] = Math.Min(offsets[Page],Math.Max(0,(int)(extent-viewHeight)));
            double column = (w-30)/2;
            s.Group("pages",new(left,74,w,viewHeight),() =>
            {
                if (Page == 0) Saving(s,column,scroll);
                else Behavior(s,column,scroll);
                if (extent > viewHeight)
                    s.Box("thumb",new(w-8,scroll*viewHeight/extent,6,viewHeight*viewHeight/extent),Colors.Muted);
            },new(scroll,(int)viewHeight,(int)Math.Max(extent,viewHeight)),Titles[Page]);
        }
        s.Button("save",new(left,foot,116,42),"Сохранить",selected:true);
        s.Button("back",new(left+126,foot,92,42),"Назад");
        if (Status != "") s.Label("result",new(left,height-30,w,28),Status,13,status:true);
    }

    private void Saving(FormSurface s,double w,int scroll)
    {
        var a = new Column(this,s,0,w,scroll);
        a.Card("backup","Резервное копирование",320);
        a.Path("backupPath","Выбрать…");
        a.Hint("Резервные копии хранятся отдельно от проектов. При перемещении хранилища проекты не перемещаются автоматически");
        a.Pair("frequency","copies",.58);
        a.Hint("Старые копии автоматически удаляются. Это не влияет на историю версий автосохранения");
        a.Action("backupNow","Создать резервную копию");
        a.Card("graph","Блок-схемы",390);
        a.Field("extended");
        a.Pair("glow","smooth");
        a.Inline("gradient",130);
        a.Pair("badge","expand",.5,42);
        a.Action("clearRecent","Очистить раздел «Недавнее»");
        var b = new Column(this,s,w+18,w,scroll);
        b.Card("autosave","Автосохранение",290);
        b.Field("autosave");
        b.Field("versions");
        b.Field("history");
        b.Action("versionsOpen","Просмотреть историю");
        b.Card("keys","Горячие клавиши",124);
        b.Action("keysOpen","Настроить горячие клавиши");
    }

    private void Behavior(FormSurface s,double w,int scroll)
    {
        var a = new Column(this,s,0,w,scroll);
        a.Card("launch","Поведение при запуске",336);
        a.Field("startup");
        a.Path("startupProject","Выбрать проект…",false);
        a.Hint("Если выбран проект, но он был удалён или перемещён, KNE откроет главный экран и покажет предупреждение");
        a.Field("multiple");
        a.Pair("player","api");
        a.Card("breaks","Ограничение по времени",416);
        a.Field("break");
        a.Field("interval");
        a.Field("breakType");
        a.Hint("Мягкое напоминание предлагает взять перерыв для вашего здоровья и использует настройки некритичных уведомлений.");
        a.Field("duration");
        a.Field("work");
        a.Action("reset","Сбросить статистику");
        var b = new Column(this,s,w+18,w,scroll);
        b.Card("messages","Уведомления",548);
        b.Field("soundEnabled");
        b.Field("sound");
        b.Path("soundFile","Выбрать WAV…",false);
        b.Field("toasts");
        b.Field("aggregate");
        b.Caption("Когда показывать уведомления");
        b.Field("minimized");
        b.Field("tips");
        b.Hint("После закрытия KNE работа завершается; новые уведомления не отправляются.");
        b.Action("notify","Проверить уведомления");
        b.Hint("Уведомления используют Windows Action Center. Убедитесь, что KNE разрешён в параметрах уведомлений Windows");
    }

    private sealed class Column(SettingsSheet owner,FormSurface s,double x,double width,int scroll)
    {
        private double top,next;
        private int sequence;
        private double X => x+18;
        private double Y => top-scroll;
        private double W => width-36;
        private string HintKey => $"hint/{(int)x}/{sequence++}";

        internal void Card(string id,string title,double height)
        {
            top = next;
            s.Box("card/"+id,new(x,Y,width,height),s.Colors.Surface,s.Colors.Border);
            s.Label("heading/"+id,new(X,Y+13,W,32),title,21);
            next += height+12;
            top += 54;
        }
        internal void Hint(string text)
        {
            double h = Math.Max(18,s.Height(text,W,11)+2);
            s.Label(HintKey,new(X,Y,W,h),text,11,s.Colors.Muted,true);
            top += h+6;
        }
        internal void Caption(string text)
        {
            s.Label(HintKey,new(X,Y,W,23),text);
            top += 25;
        }
        private void Place(string id,double left,double width,double label)
        {
            var value = owner.fields[id];
            if (label>0) s.Label("label/"+id,new(left,Y,width,label),value.Name,wrap:true);
            owner.positions[id] = (top,top+label+34);
            s.Field(value,new(left,Y+label,width,34));
        }
        internal void Field(string id,bool caption=true)
        {
            int label = !caption || owner.fields[id] is FlagValue ? 0 : 23;
            Place(id,X,W,label);
            top += label+42;
        }
        internal void Inline(string id,double width)
        {
            s.Label("label/"+id,new(X,Y+6,W-width-10,23),owner.fields[id].Name);
            Place(id,X+W-width,width,0);
            top += 42;
        }
        internal void Pair(string first,string second,double ratio=.5,double label=23)
        {
            double half = (W-12)*ratio;
            Place(first,X,half,label);
            Place(second,X+half+12,W-12-half,label);
            top += label+42;
        }
        internal void Path(string id,string label,bool caption=true)
        {
            double button = Math.Max(105,s.Measure(label)+25);
            Place(id,X,W-button-8,caption ? 23 : 0);
            if (caption) top += 23;
            owner.positions["browse/"+id] = (top,top+34);
            s.Button("browse/"+id,new(X+W-button,Y,button,34),label,owner.fields[id].Enabled);
            top += 42;
        }
        internal void Action(string action,string label)
        {
            owner.positions[action] = (top,top+36);
            s.Button(action,new(X,Y,Math.Min(W,s.Measure(label)+30),36),label,owner.Available(action));
            top += 42;
        }
    }
}
