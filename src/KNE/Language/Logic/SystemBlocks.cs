// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE;

internal sealed record SystemBlock(ScriptNodeKind Kind, string Title, string[] Parameters, string Result, string Description)
{
    internal string Function { get; } = LuaSystemFunctions.NamesById[Kind.ToString()];
}

internal static class SystemBlocks
{
    internal static readonly IReadOnlyDictionary<ScriptNodeKind, SystemBlock> All = new SystemBlock[]
    {
        new(ScriptNodeKind.PersistentSet, "Установить глобальную переменную", ["key", "value"], "", "Записать значение, которое будет доступно во всех сохранениях и следующих запусках игры."),
        new(ScriptNodeKind.PersistentGet, "Получить глобальную переменную", ["key"], "state", "Считать глобальное значение и записать его в переменную сценария."),
        new(ScriptNodeKind.PersistentHas, "Проверить глобальную переменную", ["key"], "state", "Проверить, существует ли глобальная переменная. Возвращает «да» и для сохранённого значения false."),
        new(ScriptNodeKind.PersistentClear, "Очистить все глобальные переменные", [], "", "После подтверждения игроком очистить все глобальные переменные и счётчик запусков."),
        new(ScriptNodeKind.PersistentDelete, "Очистить глобальную переменную", ["key"], "", "Удалить одну глобальную переменную по имени."),
        new(ScriptNodeKind.SaveNamed, "Принудительное сохранение", ["slot"], "", "Сохранить игру в указанный слот. После загрузки сценарий продолжится со следующего блока."),
        new(ScriptNodeKind.SaveExists, "Проверить слот сохранения", ["slot"], "state", "Проверить, существует ли указанный слот сохранения."),
        new(ScriptNodeKind.SaveRead, "Получить данные из сохранения", ["slot", "key"], "state", "Считать значение переменной из указанного слота без загрузки сцены."),
        new(ScriptNodeKind.SaveDelete, "Удалить сохранение", ["slot"], "", "Удалить указанный слот сохранения этой игры."),
        new(ScriptNodeKind.SaveList, "Получить список сохранений", [], "list", "Записать имена доступных слотов в список."),
        new(ScriptNodeKind.RealTime, "Получить реальное время", [], "state", "Получить текущий час, минуту и день недели по системным часам."),
        new(ScriptNodeKind.RealDate, "Получить реальную дату", ["format"], "state", "Получить текущую дату и строку в выбранном формате."),
        new(ScriptNodeKind.PlayTime, "Получить время игры", [], "state", "Получить число активных минут в текущем прохождении."),
        new(ScriptNodeKind.BuildVersion, "Получить версию билда", [], "state", "Получить версию игры из метаданных проекта."),
        new(ScriptNodeKind.LaunchCount, "Получить количество запусков", [], "state", "Получить число запусков игры из глобального хранилища."),
        new(ScriptNodeKind.RestartGame, "Перезапустить игру", [], "", "Перезапустить игру и заново загрузить её настройки."),
        new(ScriptNodeKind.ExitGame, "Выход на рабочий стол", [], "", "Закрыть игровое окно и завершить текущую сессию."),
        new(ScriptNodeKind.MainMenu, "Вернуться в главное меню", [], "", "Завершить текущую сессию и открыть главное меню."),
        new(ScriptNodeKind.MinimizeGame, "Свернуть окно", [], "", "Свернуть игровое окно в панель задач."),
        new(ScriptNodeKind.FullscreenGame, "Развернуть на весь экран", [], "", "Перевести игру в полноэкранный режим."),
        new(ScriptNodeKind.WindowedGame, "Вернуться в оконный режим", [], "", "Вернуть игру из полноэкранного режима в окно."),
        new(ScriptNodeKind.OpenBrowser, "Открыть ссылку в браузере", ["url"], "", "После разрешения игрока открыть ссылку HTTP или HTTPS в браузере."),
        new(ScriptNodeKind.ClipboardWrite, "Копировать в буфер обмена", ["text"], "", "После разрешения игрока скопировать текст в системный буфер обмена."),
        new(ScriptNodeKind.ClipboardRead, "Получить текст из буфера обмена", [], "state", "После разрешения игрока считать текст из системного буфера обмена."),
        new(ScriptNodeKind.Screenshot, "Сделать скриншот", ["path"], "state", "После разрешения игрока сохранить снимок игрового окна в PNG внутри проекта."),
        new(ScriptNodeKind.FileRead, "Прочитать текстовый файл", ["path"], "state", "Считать текст из файла UTF-8 в переменную. Действуют разрешения и границы доступа проекта."),
        new(ScriptNodeKind.FileWrite, "Записать / Дописать в файл", ["path", "text", "mode"], "", "Создать файл UTF-8, заменить его содержимое или дописать текст."),
        new(ScriptNodeKind.PathExists, "Проверить существование файла/папки", ["path"], "state", "Проверить, существует ли файл или папка по указанному пути."),
        new(ScriptNodeKind.FileSize, "Получить размер файла", ["path", "unit"], "state", "Получить размер файла в байтах или выбранной единице."),
        new(ScriptNodeKind.FileList, "Получить список файлов в папке", ["path"], "list", "Записать имена файлов указанной папки в список."),
        new(ScriptNodeKind.DirectoryCreate, "Создать папку", ["path"], "", "Создать папку по указанному пути."),
        new(ScriptNodeKind.ProjectPath, "Получить путь к папке проекта", [], "state", "Получить абсолютный путь к корневой папке игры."),
        new(ScriptNodeKind.FreezeScan, "Заморозить и сканировать", ["unfreeze", "seconds"], "state", "Приостановить игру, проверить проект и показать отчёт до выбранного сигнала продолжения."),
        new(ScriptNodeKind.DeviceInfo, "Инфо о устройстве", [], "state", "Получить название операционной системы и записать его в переменную сценария."),
        new(ScriptNodeKind.ShowFps, "Скрыть/Показать FPS", ["visible"], "", "Показать или скрыть счётчик частоты кадров в игровом окне."),
        new(ScriptNodeKind.Watermark, "Водяной знак", ["text", "position", "opacity"], "", "Показать текст поверх игры в выбранном положении и с заданной непрозрачностью. Пустой текст скрывает знак."),
        new(ScriptNodeKind.ShowInput, "Отображение ввода", ["visible"], "", "Показать или скрыть последнюю нажатую клавишу или кнопку мыши в игровом окне."),
        new(ScriptNodeKind.GlobalTimer, "Глобальный таймер", ["action", "clock_format"], "", "Показать, скрыть или обнулить счётчик активного времени игры в выбранном формате."),
        new(ScriptNodeKind.BuildInfo, "Инфо о билде", [], "state", "Записать название, версию, автора, команду и формат сборки в переменную сценария."),
        new(ScriptNodeKind.ConnectFont, "Подключить шрифт", ["font_path", "alias"], "", "Подключить файл TTF или OTF из проекта под именем для использования в репликах."),
        new(ScriptNodeKind.ShowVideo, "Показать видео", ["video_path", "video_mode", "video_x", "video_y", "video_width", "video_height", "video_allow_skip", "video_skip_key"], "",
            "Воспроизвести видеоролик из проекта на всём игровом экране или в выбранной области."),
        new(ScriptNodeKind.EnableConsole, "Включить консоль", [], "", "Открыть игровую консоль и разрешить её вызов настроенным сочетанием клавиш."),
        new(ScriptNodeKind.DisableConsole, "Отключить консоль", [], "", "Закрыть игровую консоль и отключить её вызов до следующего включения."),
        new(ScriptNodeKind.GlobalPause, "Глобальная пауза", ["seconds", "allow_test_resume"], "", "Приостановить выполнение и ввод в игре на указанное время. Значение −1 задаёт бессрочную паузу."),
    }.ToDictionary(block => block.Kind);

    internal static string? Note(ScriptNodeKind kind) => kind switch
    {
        ScriptNodeKind.EnableConsole or ScriptNodeKind.DisableConsole => "Этот блок игнорирует правило безопасности в настройках проекта",
        ScriptNodeKind.GlobalPause => "Ни в коем случае не ставьте -1 если не знаете как разморозить",
        ScriptNodeKind.ShowVideo => "Координаты области задаются для экрана 1280×720. Доступные форматы зависят от установленных кодеков Windows.",
        _ => null
    };

    internal static string Default(string parameter) => parameter switch
    {
        "key" => "player_name",
        "slot" => "BeforeChapter3",
        "format" => "dd.MM.yyyy",
        "mode" => "write",
        "unit" => "bytes",
        "unfreeze" => "left",
        "seconds" => "5",
        "visible" or "video_allow_skip" => "true",
        "allow_test_resume" => "false",
        "video_skip_key" => "Escape",
        "opacity" => "100",
        "position" => "top_right",
        "action" => "show",
        "clock_format" => "HH:mm:ss",
        "alias" => "dialogue_font",
        "path" => ".",
        "video_path" => "game/video/intro.mp4",
        "video_mode" => "fullscreen",
        "video_x" or "video_y" => "0",
        "video_width" => "640",
        "video_height" => "360",
        _ => ""
    };
    internal static LogicOperand DefaultOperand(string parameter) =>
        new(parameter switch
        {
            "seconds" or "opacity" or "video_x" or "video_y" or "video_width" or "video_height" => "number",
            "visible" or "video_allow_skip" or "allow_test_resume" => "boolean",
            _ => "string"
        }, Default(parameter));

    internal static string? LiteralVideoPath(ScriptNode node) =>
        (node.SystemArguments?.GetValueOrDefault("video_path") ?? DefaultOperand("video_path")) is { Kind: "string" } path
            ? path.Value : null;

    internal static string Compile(ScriptNode node)
    {
        var block = All[node.Kind];
        var parameters = block.Parameters.AsEnumerable();
        if (node.Kind == ScriptNodeKind.ShowVideo)
            parameters = (node.SystemArguments?.GetValueOrDefault("video_mode")?.Value ?? "fullscreen") switch
            {
                "fullscreen" => ["video_path"],
                "area" => ["video_path", "video_x", "video_y", "video_width", "video_height"],
                _ => throw new ArgumentException("Выберите полноэкранный режим или область видео.")
            };
        var arguments = parameters.Select(key =>
        {
            var value = node.SystemArguments?.GetValueOrDefault(key) ?? DefaultOperand(key);
            if (value.Value is { Length: > 16000 }) throw new ArgumentException("Аргумент блока длиннее 16 000 символов.");
            return LogicCompiler.Operand(value);
        });
        if (node.Kind == ScriptNodeKind.ShowVideo)
        {
            bool skip = (node.SystemArguments?.GetValueOrDefault("video_allow_skip")?.Value ?? "true") == "true";
            string key = node.SystemArguments?.GetValueOrDefault("video_skip_key")?.Value ?? "Escape";
            if (!skip) arguments = arguments.Append("false");
            else if (key != "Escape")
            {
                _ = VideoSkipShortcut.Parse(key);
                arguments = arguments.Append(VisualScript.Quote(key));
            }
        }
        string call = block.Function + "(" + string.Join(", ", arguments) + ")";
        if (block.Result == "") return call;
        if (!LuaSource.IsIdentifier(node.Variable) || node.Variable.Length > 80)
            throw new ArgumentException("Укажите корректное имя переменной результата.");
        string name = VisualScript.Quote(node.Variable);
        return block.Result == "list" ? $"kne_system_list({name}, {call})" : $"state[{name}] = {call}";
    }

    internal static IReadOnlySet<string> FileFunctions => LuaSystemFunctions.FileOperations;
    internal static bool UsesFileSystem(string function) => LuaSystemFunctions.UsesFileSystem(function);
    internal static bool EndsSession(ScriptNodeKind kind) => kind is ScriptNodeKind.RestartGame or ScriptNodeKind.ExitGame or ScriptNodeKind.MainMenu;
    internal static IReadOnlySet<string> FunctionNames => LuaSystemFunctions.Names;
    internal static bool IsPresentation(string name) => name is "show_fps" or "watermark" or "show_input" or "global_timer" or "connect_font";
}
