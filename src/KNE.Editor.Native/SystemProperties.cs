// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


namespace KNE;

internal sealed partial class GraphSession
{
    private static string? SystemNote(ScriptNodeKind kind) => kind switch
    {
        ScriptNodeKind.EnableConsole or ScriptNodeKind.DisableConsole => "Этот блок игнорирует правило безопасности в настройках проекта",
        ScriptNodeKind.GlobalPause => "Ни в коем случае не ставьте -1 если не знаете как разморозить",
        ScriptNodeKind.ShowVideo => "Координаты области задаются для экрана 1280×720. Доступные форматы зависят от установленных кодеков Windows.",
        _ => null
    };

    private static void SystemFields(GraphNode n,PropertyFields p)
    {
        var block=SystemCommands.All[n.Kind];
        if (SystemNote(n.Kind) is {} note) p.Hint("system",note);
        foreach (var parameter in block.Parameters)
        {
            // Hidden video settings remain in the document. The compiler only
            // consumes region coordinates in area mode and a key if skippable.
            if (parameter is "video_x" or "video_y" or "video_width" or "video_height" &&
                n.SystemArguments?.GetValueOrDefault("video_mode")?.Value!="area") continue;
            var initial=n.SystemArguments?.GetValueOrDefault(parameter)??SystemCommands.DefaultOperand(parameter);
            void Set(string kind,string value)=>(n.SystemArguments??=[])[parameter]=new(kind,value);
            if (parameter is "allow_test_resume" or "video_allow_skip")
            {
                p.Check(parameter,parameter=="allow_test_resume"
                    ?"В тестовом билде можно разморозить через Ctrl+Shift+Esc досрочно":"Разрешить пропуск видео",
                    initial.Value=="true",v=>Set("boolean",v?"true":"false"));
                continue;
            }
            if (parameter=="video_skip_key")
            {
                if (SystemCommands.CanSkipVideo(n.SystemArguments))
                    p.Text(parameter,"Клавиша или сочетание для пропуска",initial.Value,v=>Set("string",v.Trim()));
                continue;
            }
            if (parameter=="video_mode")
            {
                p.Choice(parameter,"Режим видео",initial.Value=="area"?1:0,["Весь экран","Область экрана"],
                    i=>Set("string",i==1?"area":"fullscreen"));
                continue;
            }
            string label = parameter switch
            {
                "key" => "Имя переменной", "slot" => "Имя слота", "format" => "Формат даты (например, dd.MM.yyyy)",
                "mode" => "Режим (write / append)", "unit" => "Единица (bytes / kib / mib / gib)",
                "unfreeze" => "Разморозка (left / right / key / timer)", "seconds" => "Длительность, секунды",
                "path" => "Путь", "url" => "URL (http / https)", "text" => "Текст",
                "visible" => "Показывать (true / false)", "position" => "Положение",
                "opacity" => "Непрозрачность (0–100 %)", "action" => "Действие",
                "clock_format" => "Формат времени", "font_path" => "Файл шрифта (.ttf / .otf)",
                "alias" => "Имя для тега {font=...}", "video_path" => "Файл видео относительно проекта",
                "video_x" => "Координата X", "video_y" => "Координата Y",
                "video_width" => "Ширина области", "video_height" => "Высота области", _ => "Значение"
            };
            string[] choices = parameter switch
            {
                "visible" => ["true", "false"],
                "position" => ["top_left", "top_center", "top_right", "center_left", "center", "center_right", "bottom_left", "bottom_center", "bottom_right"],
                "action" => ["show", "hide", "reset"],
                "clock_format" => ["HH:mm:ss", "mm:ss:fff"],
                _ => []
            };
            p.Options(parameter+"Type",label,initial.Kind,["string","number","boolean","variable","list"],
                kind=>Set(kind,initial.Value));
            p.Operand(parameter,label,initial.Value,value=>Set(initial.Kind,value),choices);
        }
        if (block.Result!="") p.Text("result",block.Result=="list"?"Имя списка для результата":"Записать в state",
            n.Variable,v=>n.Variable=v.Trim());
    }
}
