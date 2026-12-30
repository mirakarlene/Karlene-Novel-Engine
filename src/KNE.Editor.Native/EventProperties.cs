// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using KNE.Editor.UI;
using KNE.Graphics.Sdl;
using static KNE.ScriptNodeKind;

namespace KNE;

internal sealed partial class GraphSession
{
    private string[]? buttonIds;
    private string[] ButtonIds()
    {
        if (buttonIds!=null) return buttonIds;
        List<string> ids=["save","load","auto_save","pause","rollback","history","choice:1","choice:2","input_submit","input_cancel"];
        try
        {
            var path=PathSafety.ResolveRelative(projectRoot,"engine/screens.json");
            var layout=File.Exists(path)?ScreenLayouts.Parse(File.ReadAllText(path)):ScreenLayouts.CreateDefaults();
            foreach (var screen in layout.Screens)
                foreach (var button in screen.Elements.Where(b=>b.Type=="button"))
                    ids.Add("screen:"+screen.Name+"/"+button.Id);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidDataException or UnauthorizedAccessException)
        {
            // Keep the built-ins and manual ID available while screens.json is being repaired.
        }
        return buttonIds=ids.Distinct().ToArray();
    }

    private void EventFields(GraphNode n,PropertyFields p)
    {
        if (n.Kind==Anchor) p.Text("anchor","Имя якоря",n.Text,v=>n.Text=v.Trim());
        if (n.Kind==SendFlow)
        {
            // Labels are editable and need not be unique. Persist the node ID.
            var anchors=graph.Nodes.Where(a=>a.Kind==Anchor).ToArray();
            p.Choice("anchorTarget","Якорь в этой сцене",Array.FindIndex(anchors,a=>a.Id==n.Target),
                anchors.Select(a=>a.Text).ToArray(),i=>n.Target=anchors[i].Id);
            p.Hint("flowHint","Переход разрешён только к якорю своего потока. Якоря других параллельных веток и сцен недоступны.");
        }
        if (n.Kind==Subsystem)
        {
            p.Text("path","Файл .knegraph от корня проекта",n.Path,v=>n.Path=v.Trim());
            p.Check("waitSubsystem","Ждать полного завершения подсистемы",n.WaitForSubsystem,v=>n.WaitForSubsystem=v);
            p.Button("browseResource","Открыть / создать подсистему…",()=>OpenNested(n.Id));
            p.Hint("nestedHint","Двойной клик по карточке открывает файл во вкладке. Конец подсистемы возвращает в родительскую схему. В фоне реплики пишутся в консоль, как у блока «Асинхронность».");
        }
        if (!TriggerData.Events.TryGetValue(n.Kind,out var kind)) return;
        var s=n.Trigger??new TriggerData {Kind=kind};
        if (n.Kind is TriggerKey or TriggerCombination)
        {
            p.Text("triggerKeys","Клавиша / сочетание",s.Keys,v=>n.Trigger=s with {Keys=TriggerKeys.Chord(v)});
            p.Button("captureKeys","Нажать нужную клавишу…",()=>panel.Command?.Invoke("graph.capture",n.Id));
        }
        if (n.Kind==TriggerButton)
        {
            p.Text("triggerButton","ID кнопки: save, load, auto_save, pause, rollback, history или screen:Имя/ID",s.Button,v=>n.Trigger=s with {Button=v.Trim()});
            var ids=ButtonIds();
            p.Choice("buttonPicker","ID кнопки",Array.IndexOf(ids,s.Button),ids,i=>
            {
                p.Forget("triggerButton");
                n.Trigger=s with {Button=ids[i]};
            },caption:false);
        }
        if (n.Kind is TriggerHotspot or TriggerPointerEnterZone)
        {
            p.Number("zoneX","X зоны",s.X,v=>n.Trigger=s with {X=v});
            p.Number("zoneY","Y зоны",s.Y,v=>n.Trigger=s with {Y=v});
            p.Number("zoneWidth","Ширина зоны",s.Width,v=>n.Trigger=s with {Width=v});
            p.Number("zoneHeight","Высота зоны",s.Height,v=>n.Trigger=s with {Height=v});
            p.Hint("zone","Координаты задаются в игровой области, а не во внешнем окне. Правая и нижняя границы не входят в зону.");
        }
        if (n.Kind==TriggerSequence)
        {
            p.Text("sequence","Клавиши по порядку, через запятую",s.Keys,v=>n.Trigger=s with {Keys=TriggerKeys.Sequence(v)});
            p.Hint("seq","Например ↑, ↑, ↓, ↓, ←, →, ←, →, B, A. Удержание клавиши не добавляет повторных нажатий.");
        }
        if (n.Kind is TriggerDoubleClick or TriggerGesture)
            Select("mouseButton","Кнопка мыши",s.ResolvedMouseButton,[("left","Левая"),("right","Правая"),("middle","Средняя")],
                v=>n.Trigger=s with {MouseButton=v});
        if (n.Kind==TriggerDoubleClick)
            p.Number("clickInterval","Интервал между кликами, мс",s.ResolvedDoubleClickMilliseconds,v=>n.Trigger=s with {DoubleClickMilliseconds=v});
        if (n.Kind==TriggerLongPress)
        {
            Select("holdInput","Удерживать",s.MouseButton??"key",[("key","Клавишу"),("left","Левую кнопку мыши"),("right","Правую кнопку мыши")],
                v=>n.Trigger=s with {MouseButton=v=="key"?null:v});
            p.Text("holdKey","Клавиша, если выбрана клавиатура",s.Keys,v=>n.Trigger=s with {Keys=s.MouseButton==null?TriggerKeys.Single(v):v.Trim()});
            p.Number("holdTime","Время удержания, с",s.ResolvedHoldSeconds,v=>n.Trigger=s with {HoldSeconds=v});
        }
        (string Id,string Text)[] modes = n.Kind switch
        {
            TriggerWheel => [("up", "Вверх"), ("down", "Вниз"), ("both", "В обоих направлениях")],
            TriggerFocus => [("gained", "Получение фокуса"), ("lost", "Потеря фокуса"), ("both", "Оба события")],
            TriggerResize => [("changing", "Каждый кадр изменения"), ("finished", "Только после завершения изменения")],
            TriggerClipboard => [("copy", "Копирование (Ctrl+C)"), ("paste", "Вставка (Ctrl+V)"), ("cut", "Вырезание (Ctrl+X)")],
            TriggerGesture => [("circle", "Круг"), ("up", "Линия вверх"), ("down", "Линия вниз"), ("left", "Линия влево"), ("right", "Линия вправо")],
            _ => []
        };
        if (modes.Length>0) Select("eventMode","Когда срабатывает",s.ResolvedMode,modes,v=>n.Trigger=s with {Mode=v});
        p.Check("once","Сработать только один раз",s.Once,v=>n.Trigger=s with {Once=v});
        p.Hint("eventHint","Вход подключён: ветка ждёт событие, затем выполняет блоки после выхода. Без входящей связи: независимый обработчик регистрируется при входе в сцену и действует до выхода из неё. Занятый обработчик повторно не запускается.");

        void Select(string key,string name,string current,(string Id,string Text)[] options,Action<string> write)=>
            p.Choice(key,name,Array.FindIndex(options,o=>o.Id==current),options.Select(o=>o.Text).ToArray(),i=>write(options[i].Id));
    }
}
