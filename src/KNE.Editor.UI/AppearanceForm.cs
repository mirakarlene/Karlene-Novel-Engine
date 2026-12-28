// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed record FormOption(string Id, string Name);
internal sealed record FormLayer(string Id, string Name, UiRect Bounds);

internal sealed record AppearanceData(FormOption[] Screens, FormLayer[] Layers, string? ScreenId, string? ElementId,
    bool Gameplay, bool Opacity, Func<string,string> Read, Func<string,FormOption[]> Options, string Status);

// Keys identify commands and document objects, not row offsets. Neither a
// layer reorder nor scrolling should transfer a draft to a different object.
internal sealed class AppearanceForm : IFrameReceiver, IDisposable
{
    private sealed class Item : UiComponent<UiVisual>
    {
        protected override UiVisual Describe() => Parameters;
    }

    private readonly Dictionary<string,UiEditor> editors = [];
    private readonly List<(string Key, int Panel, double Y, double Height)> order = [];
    private readonly double[] scroll = new double[3], maximum = new double[3];
    private readonly Action<string,string> edit;
    private readonly Action<string> command;
    private readonly IUiClipboard? clipboard;
    private readonly IUiTextMetrics metrics;
    private AppearanceData data;
    private string? expanded;
    private const uint TextColor = 0xfff4f2fa, Accent = 0xffffa04b;
    internal UiRoot Root { get; }
    internal UiFrame Frame { get; private set; }
    internal UiViewport View { get; private set; }
    internal UiTransform Canvas { get; private set; }
    internal string? Focused => Frame.Nodes.FirstOrDefault(n => n.Id == Root.Input.Focused).Key;
    internal bool Typing => Focused is {} key && editors.ContainsKey(key);
    internal bool Confirming { get; private set; }
    internal bool Expanded(string key) => key == expanded;

    internal AppearanceForm(UiViewport view, IUiTextMetrics metrics, AppearanceData data,
        Action<string,string> edit, Action<string> command, IUiClipboard? clipboard = null)
    {
        this.edit = edit;
        this.command = command;
        this.data = data;
        this.clipboard = clipboard;
        this.metrics = metrics;
        Root = new(this, metrics);
        Root.Input.Invoked += Invoke;
        Resize(view);
    }

    void IFrameReceiver.Receive(UiFrame frame) => Frame = frame;

    internal void Resize(UiViewport view)
    {
        Root.Input.CancelPress();
        View = view;
        Root.SetViewport(view);
        Layout();
    }

    internal void Set(AppearanceData next)
    {
        // A text field's own undo stack may not cross document items.
        if (next.ScreenId != data.ScreenId || next.ElementId != data.ElementId) editors.Clear();
        data = next;
        Layout();
    }

    internal void Confirm(bool show)
    {
        expanded = null;
        Confirming = show;
        Layout();
    }

    private void Layout()
    {
        var size = View.LogicalSize;
        double height = size.Height - 100;
        order.Clear();
        var children = new List<UiElement>();
        var list = children;
        int panel = 0;
        double width = 0, y = 0;
        void Add(string key, string name, UiRect r, string role = "button", string? value = null,
            bool? selected = null, bool disabled = false, string? display = null)
        {
            bool hit = role != "text";
            if (hit && !disabled) order.Add((key,panel,r.Y,r.Height));
            UiEditor? editor = null;
            if (role == "edit" && (!editors.TryGetValue(key,out editor) || editor.Value != value))
                editors[key] = editor = new(value!, singleLine:key != "ElementText");
            string label = display ?? name;
            var semantic = new UiSemantics(role,name,value,disabled,selected,
                hit ? role == "edit" ? "setValue" : "invoke" : null);
            var visual = new UiVisual(new(Width:r.Width,Height:r.Height,Padding:hit ? 6 : 1),
                new(r.X,r.Y - scroll[panel]),semantic,HitTest:hit,
                Fill:!hit ? null : selected == true ? 0xff584369u : role == "edit" ? 0xff171423u : 0xff352e45u,
                Outline:hit ? selected == true ? Accent : 0xff655c77u : null,
                Text:new(editor == null ? label : "",hit ? 14 : 13,disabled ? 0xffb0a9be : TextColor,
                    Wrap:r.Height >= 42),Editor:editor,FocusColor:Accent);
            list.Add(UiElement.Create<Item,UiVisual>(key,visual));
        }
        void Row(string key,string name,string role = "button",bool? selected = null,bool disabled = false)
        {
            double h = role == "text" ? 22 : 32;
            if (role == "listitem" && metrics.Measure(name,14).Width > width-12)
                h = 52;
            Add(key,name,new(10,y,width,h),role,selected:selected,disabled:disabled);
            y += h + 4;
        }
        void Field(string key,string label,bool disabled = false)
        {
            string value = data.Read(key);
            if (key is "MotionLoop" or "AnimateBackground")
            {
                bool on = bool.Parse(value);
                Add(key,label,new(10,y,width,32),"checkbox",value,on,disabled,"      " + label);
                y += 38;
                return;
            }
            Row("label/" + key,label,"text");
            var options = data.Options(key);
            double h = key == "ElementText" ? 68 : 32;
            string current = options.FirstOrDefault(o => o.Id == value)?.Name ?? value;
            Add(key,label,new(10,y,width,h),options.Length == 0 ? "edit" : "combobox",value,
                disabled:disabled,display:"      " + current);
            y += h + 6;
            if (expanded == key)
                foreach (var option in options)
                    Row("option/" + option.Id,option.Name,"listitem",option.Id == value);
        }
        void Start(int side,double w)
        {
            panel = side;
            width = w - 20;
            y = 10;
            list = [];
        }
        void End(double x)
        {
            maximum[panel] = Math.Max(0,y + 8 - height);
            children.Add(UiElement.Create<Item,UiVisual>("column/" + panel,
                new(new(Width:width+20,Height:height),new(x,50),new("group",panel == 1 ? "Экраны и элементы" : "Свойства и фон"),
                    Fill:0xff241e32),list.ToArray()));
        }

        Add("save","Сохранить оформление",new(10,9,200,32));
        Add("undo","Отменить",new(218,9,114,32));
        Add("redo","Повторить",new(340,9,114,32));
        Add("preview","Просмотр движения",new(462,9,190,32));
        Start(1,200);
        Row("screens","Экраны","text");
        foreach (var s in data.Screens) Row("screen/" + s.Id,s.Name,"listitem",s.Id == data.ScreenId);
        Field("ScreenName","Имя экрана");
        Field("ScreenRole","Роль экрана",data.Gameplay);
        Row("addScreen","Добавить");
        Row("rename","Имя");
        Row("deleteScreen","Удалить",disabled:data.Gameplay);
        Row("elements","Элементы · снизу вверх","text");
        foreach (var layer in data.Layers) Row("layer/" + layer.Id,layer.Name,"listitem",layer.Id == data.ElementId);
        Field("NewType","Тип элемента",data.Gameplay);
        Row("addElement","+ Элемент",disabled:data.Gameplay);
        Row("deleteElement","Удалить элемент",disabled:data.ElementId == null);
        Row("raise","↑  Выше",disabled:data.ElementId == null);
        Row("lower","↓  Ниже",disabled:data.ElementId == null);
        End(0);

        double scale = Math.Min((size.Width-524)/1280,height/720);
        Canvas = new(200+(size.Width-500-1280*scale)/2,50+(height-720*scale)/2,scale);
        var pieces = data.Layers.Select(layer => UiElement.Create<Item,UiVisual>("piece/" + layer.Id,
            new(new(Width:layer.Bounds.Width,Height:layer.Bounds.Height),new(layer.Bounds.X,layer.Bounds.Y),
                new("image",layer.Name,Selected:layer.Id == data.ElementId),HitTest:true))).ToArray();
        children.Add(UiElement.Create<Item,UiVisual>("canvas",new(new(Width:1280,Height:720),
            new(Canvas.X,Canvas.Y,scale),new("group","Холст"),HitTest:true),pieces));

        Start(2,300);
        Row("properties","Свойства элемента","text");
        bool disabled = data.ElementId == null || data.Gameplay;
        foreach (var (key,name) in Fields)
        {
            if (key == "ElementOpacity" && !data.Opacity) continue;
            Field(key,name,disabled);
        }
        Row("apply","Применить элемент",disabled:disabled);
        Row("background","Фон проекта","text");
        Field("PaletteChoice","Палитра");
        Field("PatternChoice","Узор");
        Field("BackgroundColor","Цвет фона");
        Field("PatternColor","Цвет узора");
        Field("BackgroundPath","Кастомный фон (путь или пусто)");
        Field("AnimateBackground","Движение фона");
        Field("AnimationSpeed","Скорость 0.1–3");
        Field("WaveAmplitude","Амплитуда 0–80");
        Row("theme","Применить палитру / фон");
        End(size.Width-300);

        // A collapsed list can shorten the panel while it is scrolled.
        // Recompute placements once with the clamped offsets.
        if (scroll[1] > maximum[1] || scroll[2] > maximum[2])
        {
            for (int i=1;i<=2;i++) scroll[i] = Math.Min(maximum[i],scroll[i]);
            Layout();
            return;
        }
        panel = 0;
        list = children;
        Add("status",data.Status,new(10,size.Height-46,size.Width-20,44),"text");
        if (Confirming)
        {
            order.Clear();
            list = [];
            Add("question","Сохранить изменения оформления?",new(18,16,382,24),"text");
            Add("yes","Да",new(18,54,112,32));
            Add("no","Нет",new(142,54,112,32));
            Add("cancel","Отмена",new(266,54,116,32));
            children.Add(UiElement.Create<Item,UiVisual>("close",new(new(Width:400,Height:106),
                new((size.Width-400)/2,(size.Height-106)/2),new("dialog","Оформление",Modal:true),
                Fill:0xff241e32,Outline:Accent),list.ToArray()));
        }
        Root.SetContent(UiElement.Create<Item,UiVisual>("appearance",new(Semantics:new("group","Оформление")),children.ToArray()));
        Root.TryPresent();
    }

    private static readonly (string Key,string Name)[] Fields =
    [
        ("ElementText","Текст · {{title}} — название игры"), ("ElementAction","Действие"),
        ("TargetScreen","Целевой экран"), ("ElementImage","Путь изображения от проекта"),
        ("ElementX","X"), ("ElementY","Y"), ("ElementWidth","Ширина"), ("ElementHeight","Высота"),
        ("ElementFont","Шрифт"), ("MotionOrder","Порядок движения"), ("MotionX","Вектор X"), ("MotionY","Вектор Y"),
        ("MotionDelay","Задержка, с"), ("MotionDuration","Длительность, с"), ("ElementOpacity","Непрозрачность, %"),
        ("MotionLoop","Цикл туда и обратно")
    ];

    private void Invoke(long id)
    {
        string key = Frame.Nodes.First(n => n.Id == id).Key;
        if (key.StartsWith("option/") && expanded is {} field)
        {
            expanded = null;
            edit(field,key[7..]);
            Focus(field);
        }
        else if (data.Options(key).Length > 0)
        {
            expanded = expanded == key ? null : key;
            Layout();
            Focus(key);
        }
        else
        {
            expanded = null;
            if (key is "MotionLoop" or "AnimateBackground") edit(key,(!bool.Parse(data.Read(key))).ToString());
            else command(key);
        }
    }

    internal void Focus(string key)
    {
        var row = order.FirstOrDefault(r => r.Key == key);
        if (row.Key == null) return;
        if (row.Panel != 0)
        {
            double h = View.LogicalSize.Height-100;
            ref var offset = ref scroll[row.Panel];
            if (row.Y < offset || row.Y+row.Height > offset+h)
            {
                offset = Math.Clamp(row.Y < offset ? row.Y-30 : row.Y+row.Height-h+6,0,maximum[row.Panel]);
                Layout();
            }
        }
        Root.Input.Focus(Frame.Nodes.First(n => n.Key == key).Id);
        Root.TryPresent();
    }

    internal void Wheel(double x,int steps)
    {
        if (Confirming) return;
        double local = View.Projection.ToLocal(x,0).Item1;
        int side = local < 200 ? 1 : local >= View.LogicalSize.Width-300 ? 2 : 0;
        if (side == 0) return;
        Root.Input.CancelPress();
        scroll[side] = Math.Clamp(scroll[side]-steps*64,0,maximum[side]);
        Layout();
    }

    internal void Key(UiKey key,bool shift=false)
    {
        if (key == UiKey.Tab || (!Typing && key is UiKey.Down or UiKey.Up))
        {
            int i = order.FindIndex(r => r.Key == Focused);
            bool back = key == UiKey.Up || (key == UiKey.Tab && shift);
            if (i < 0) i = back ? 0 : -1;
            Focus(order[(i+(back ? -1 : 1)+order.Count)%order.Count].Key);
        }
        else if (key == UiKey.Enter && Focused == "ElementText") Text("\n");
        else if (key == UiKey.Escape)
        {
            if (Confirming) Confirm(false);
            else { expanded = null; Layout(); }
        }
        else
        {
            Root.Input.Key(key,shift,clipboard:clipboard);
            SyncText();
        }
    }

    internal void Text(string value)
    {
        Root.Input.Text(value);
        SyncText();
    }

    private void SyncText()
    {
        if (Focused is {} key && editors.TryGetValue(key,out var editor) && data.Read(key) != editor.Value)
            edit(key,editor.Value);
        Root.TryPresent();
    }

    public void Dispose()
    {
        Root.Input.Invoked -= Invoke;
        Root.Dispose();
    }
}
