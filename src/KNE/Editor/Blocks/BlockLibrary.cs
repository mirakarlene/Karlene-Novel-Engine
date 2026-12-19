// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE;

/// <summary>A category in the visual command library.</summary>
public sealed record BlockGroup(string Id, string Title, string Color, string Icon = "");

/// <summary>A selectable command with a description and category color.</summary>
public sealed record BlockDefinition(ScriptNodeKind Kind, string Group, string Title, string Description, string Color, PluginBlock? Plugin = null, string? LuaOperation = null);

/// <summary>The grouped library and defaults used when creating a new visual block.</summary>
public static class BlockLibrary
{
    /// <summary>Groups in the author-facing order.</summary>
    internal static IReadOnlyList<BlockGroup> BuiltInGroups { get; } = [
        new("terminals", "Начало и конец", "#64748B"), new("narrative", "Нарратив", "#C65C16"),
        new("logic", "Логика", "#2563A6"), new("visual", "Визуал", "#8246B3"),
        new("audio", "Звук", "#228052"), new("flows", "Потоки", "#C44A88"), new("calculations", "Вычисления", "#83CFF0"), new("async", "Асинхронность", "#BA3846"), new("triggers", "Триггеры", "#8B5A35"),
        new("configurations", "Конфигурации", "#137C83"), new("meta_system", "Мета и система", "#E3B52D"), new("shaders", "Шейдеры", "#AF5CFF"), new("plugins", "Плагины", "#6B7280")];

    /// <summary>All selectable entries with distinct narrative branching and logic comparisons.</summary>
    private static IReadOnlyList<BlockDefinition> BuiltInDefinitions { get; } = Build();
    public static IReadOnlyList<BlockGroup> Groups => PluginCatalog.Current?.ExtendGroups(BuiltInGroups) ?? BuiltInGroups;
    public static IReadOnlyList<BlockDefinition> Definitions => PluginCatalog.Current?.ExtendDefinitions(BuiltInDefinitions) ?? BuiltInDefinitions;

    /// <summary>Creates a custom block with persistent ports and parameter defaults.</summary>
    public static ScriptNode Create(BlockDefinition entry)
    {
        if (entry.Kind == ScriptNodeKind.Start && entry.Group == "lua_flow") return new() { Kind = ScriptNodeKind.Start };
        if (entry.LuaOperation != null) return VisualLuaCatalog.Create(entry.LuaOperation);
        if (entry.Plugin is not { } block) return Create(entry.Kind, entry.Group);
        return new ScriptNode { Kind = ScriptNodeKind.Plugin, Category = entry.Group,
            Plugin = new() { BlockId = block.Id, Title = block.Title, Icon = block.Icon, Color = block.Color, Inputs = block.Inputs?.ToArray() ?? ["Вход"],
                Parameters = new System.Text.Json.Nodes.JsonObject((block.Parameters ?? []).Select(p => new KeyValuePair<string, System.Text.Json.Nodes.JsonNode?>(p.Id, PluginApi.ParameterDefault(p))))
            },
            Options = (block.Outputs ?? ["Далее"]).Select(port => new ScriptOption { Text = port }).ToList() };
    }

    private static IReadOnlyList<BlockDefinition> Build()
    {
        var entries = new List<BlockDefinition>();
        void Add(ScriptNodeKind kind, string title, string description)
        {
            string group = CommandCatalog.Category(kind) ?? throw new InvalidOperationException(kind.ToString());
            string color = kind switch
            {
                ScriptNodeKind.Start => "#FFFFFF",
                ScriptNodeKind.End => "#000000",
                _ => BuiltInGroups.Single(g => g.Id == group).Color
            };
            entries.Add(new(kind, group, title, description, color));
        }
        foreach (var shader in ShaderLibrary.Definitions) Add(shader.Kind, shader.Title, shader.Description);
        Add(ScriptNodeKind.Start, "Начало", "Точка входа схемы. В одной схеме может быть только одно начало.");
        Add(ScriptNodeKind.RemoveLayerShaders, "Удалить шейдер с слоя", "Удалить эффекты с выбранной цели; можно скрыть шейдеры до следующего контейнера этого потока.");
        Add(ScriptNodeKind.RemoveAllShaders, "Удалить все шейдеры", "Очистить все активные эффекты; можно скрыть шейдеры до следующего контейнера этого потока.");
        Add(ScriptNodeKind.End, "Конец", "Главное меню, специальный экран, закрытие игры или возврат из вызова.");
        Add(ScriptNodeKind.Dialogue, "Реплика", "Текст в диалоговом окне с именем говорящего или от рассказчика.");
        Add(ScriptNodeKind.TextInput, "Ввод текста", "Запросить ответ игрока, сохранить в переменную и выбрать ветку по результату.");
        Add(ScriptNodeKind.Choice, "Выбор", "Варианты ответа с отдельными выходами и условной блокировкой.");
        Add(ScriptNodeKind.TimedChoice, "Выбор с таймером", "Автоматический выбор по истечении времени; полоса или числовой таймер.");
        Add(ScriptNodeKind.Branching, "Ветвление", "Выбрать ветку по переменной и заданному значению; не добавляет реплику.");
        Add(ScriptNodeKind.Comment, "Комментарий", "Заметка автора. Не выполняется и может оставаться без связей.");
        Add(ScriptNodeKind.Title, "Титр", "Текст поверх сцены вне диалогового окна. Пустой текст скрывает титр.");
        Add(ScriptNodeKind.GotoScene, "Перейти на сцену", "goto: перейти в другую функцию без возврата в эту ветку.");
        Add(ScriptNodeKind.CallScene, "Вызвать сцену", "call: выполнить другую функцию и продолжить после вызова.");
        Add(ScriptNodeKind.Anchor, "Якорь", "Именованная точка возврата внутри текущего потока и сцены.");
        Add(ScriptNodeKind.SendFlow, "Отправить поток", "Перейти к выбранному якорю своего потока, не переходя в другую сцену.");
        Add(ScriptNodeKind.ConditionalGoto, "Условный переход", "Если условие истинно — перейти в указанную функцию; иначе продолжить эту ветку.");
        Add(ScriptNodeKind.Subsystem, "Подсистема", "Вложенная блок-схема из файла: ждать завершения или продолжать параллельно. Двойной клик открывает / создаёт файл.");
        foreach (var kind in Enum.GetValues<ScriptNodeKind>().Where(CalculationCompiler.IsCalculation))
        {
            string description = kind switch {
                ScriptNodeKind.Arithmetic => "Сложить, вычесть, умножить или разделить два выражения.",
                ScriptNodeKind.Modulo => "Остаток A % B; делитель не может быть нулём.",
                ScriptNodeKind.Increment => "Увеличить число или переменную на 1.", ScriptNodeKind.Decrement => "Уменьшить число или переменную на 1.",
                ScriptNodeKind.Pow => "Возвести A в степень B.", ScriptNodeKind.Sqrt => "Квадратный корень неотрицательного числа.",
                ScriptNodeKind.Trigonometry => "Sin, Cos или Tan; угол задаётся в радианах.", ScriptNodeKind.Absolute => "Абсолютное значение: abs(−5) = 5.",
                ScriptNodeKind.Clamp => "Ограничить число минимумом и максимумом.", ScriptNodeKind.Round => "Ближайшее целое; половины округляются от нуля.",
                ScriptNodeKind.Floor => "Принудительно округлить вниз.", ScriptNodeKind.Ceil => "Принудительно округлить вверх.",
                ScriptNodeKind.Lerp => "Смешать A и B с коэффициентом от 0 до 1.", ScriptNodeKind.Remap => "Перевести число из исходного диапазона в новый.",
                ScriptNodeKind.WeightedRandom => "Выбрать числовое значение по таблице дробных относительных весов.",
                ScriptNodeKind.Constant => "π, τ, e, φ, π/2 или √2.", _ => "Именованный набор шагов вычислений: сохранить и вставить в другой блок формулы." };
            Add(kind, new ScriptNode { Kind = kind }.Title, description);
        }
        foreach (var (kind, trigger) in TriggerBlocks.All) Add(kind, trigger.Title, trigger.Description);
        Add(ScriptNodeKind.RegisterCharacter, "Персонаж", "Зарегистрировать имя, цвет и типографику персонажа без отображения спрайта.");
        Add(ScriptNodeKind.UpdateCharacter, "Изменить персонажа", "Изменить имя и типографику уже зарегистрированного персонажа по его ID.");
        Add(ScriptNodeKind.SetSpeaker, "Установить спикера", "Назначить профиль следующим репликам с пустым говорящим в текущей ветке.");
        Add(ScriptNodeKind.ResetSpeakers, "Сбросить спикеров", "Сбросить говорящего по умолчанию в текущей ветке; пустые реплики снова становятся рассказчиком.");
        Add(ScriptNodeKind.TextPause, "Пауза в тексте", "Ждать между репликами; разрешить или запретить пропуск кликом.");
        Add(ScriptNodeKind.ClearText, "Очистить текст", "Очистить текстовое окно мгновенно или с анимацией стирания.");
        Add(ScriptNodeKind.AutoDialogue, "Авто-пропуск", "Реплика с автоматическим переходом через заданное время.");
        Add(ScriptNodeKind.RandomBranch, "Случайная ветка", "Выбрать один выход с заданными относительными вероятностями.");
        Add(ScriptNodeKind.EffectDialogue, "Реплика с эффектом", "Анимация каждой буквы: волна, дрожание, радуга и другие эффекты.");
        Add(ScriptNodeKind.ReverseDialogue, "Обратная реплика", "Раскрыть реплику с конца, изменить порядок слов или букв.");
        Add(ScriptNodeKind.CompareVariables, "Условие", "Сравнить две переменные state без реплики или остановки игры.");
        foreach (var (kind, block) in SystemBlocks.All)
            Add(kind, block.Title, block.Description);
        Add(ScriptNodeKind.ConsoleWrite, "Запись в консоль", "Вывести сообщение в игровую консоль и продолжить сценарий.");
        Add(ScriptNodeKind.Initialization, "Инициализация", "Загрузить объявления файла при запуске игры. Меньший приоритет загружается раньше.");
        Add(ScriptNodeKind.SetVariable, "Переменная", "Записать значение в state.");
        Add(ScriptNodeKind.Switch, "Switch / Case", "Сравнить переменную с вариантами; предусмотрен выход по умолчанию.");
        Add(ScriptNodeKind.While, "Цикл While", "Повторять тело, пока условие истинно. Конец тела возвращает к проверке.");
        Add(ScriptNodeKind.ForEach, "Цикл For Each", "Перебрать значения коллекции state и выполнить тело для каждого.");
        Add(ScriptNodeKind.TryCatch, "Try / Catch", "При ошибке в теле перейти в обработчик; затем продолжить.");
        Add(ScriptNodeKind.SetFlag, "Установить флаг", "Записать true или false в логическую переменную.");
        Add(ScriptNodeKind.CheckFlag, "Проверить флаг", "Выбрать ветку по логическому значению.");
        Add(ScriptNodeKind.Random, "Случайное значение", "Число от A до B; целые границы дают целое значение. Сохранить в state.");
        foreach (var kind in Enum.GetValues<ScriptNodeKind>().Where(LogicCompiler.IsLogic)
                     .OrderBy(kind => kind is >= ScriptNodeKind.CreateList and <= ScriptNodeKind.ListRandom))
            Add(kind, LogicCompiler.Label(kind), "Работа со списками, текстом и переменными. Индексы списков начинаются с 0; результат записывается в state.");
        Add(ScriptNodeKind.Background, "Отобразить фон", "Показать изображение из проекта.");
        Add(ScriptNodeKind.HideBackground, "Скрыть фон", "Вернуть фон из оформления проекта.");
        Add(ScriptNodeKind.Character, "Отобразить спрайт", "Показать персонажа слева, по центру или справа.");
        Add(ScriptNodeKind.HideCharacter, "Скрыть спрайт", "Убрать персонажа со сцены.");
        Add(ScriptNodeKind.MoveBackground, "Передвинуть фон", "Переместить фон на X/Y за указанное время.");
        Add(ScriptNodeKind.MoveCharacter, "Передвинуть спрайт", "Переместить спрайт на X/Y за указанное время.");
        Add(ScriptNodeKind.Animation, "Анимация", "Пульсация, покачивание или появление фона/спрайта.");
        Add(ScriptNodeKind.Shake, "Тряска экрана", "Сила и длительность тряски сцены.");
        Add(ScriptNodeKind.Flash, "Вспышка экрана", "Цвет и длительность вспышки поверх сцены.");
        Add(ScriptNodeKind.Camera, "Камера · Zoom / Pan", "Масштаб и смещение камеры за указанное время.");
        Add(ScriptNodeKind.ShowScreen, "Показать экран", "Показать дополнительный экран оформления поверх игровой сцены.");
        Add(ScriptNodeKind.AudioChannel, "Настроить канал", "Громкость и повтор канала music, sfx, voice или ambient.");
        Add(ScriptNodeKind.Music, "Включить музыку", "Проиграть музыкальный ресурс в выбранном канале.");
        Add(ScriptNodeKind.StopMusic, "Остановить музыку", "Остановить канал music.");
        Add(ScriptNodeKind.Sound, "Включить звук", "Проиграть звуковой эффект в выбранном канале.");
        Add(ScriptNodeKind.StopSound, "Остановить звук", "Остановить выбранный канал.");
        Add(ScriptNodeKind.Voice, "Озвучка", "Проиграть реплику озвучки в канале voice.");
        Add(ScriptNodeKind.MasterVolume, "Общая громкость", "Общий множитель громкости от 0 до 1.");
        Add(ScriptNodeKind.Parallel, "Параллель", "Запустить ветки совместно и дождаться завершения всех.");
        Add(ScriptNodeKind.Async, "Асинхронность", "Запустить фоновые ветки и продолжить, сохранив их идентификатор.");
        Add(ScriptNodeKind.Join, "Join · ожидание веток", "Дождаться фоновых веток по сохранённому идентификатору.");
        Add(ScriptNodeKind.Timer, "Таймер", "Продолжить после заданного времени без блокировки окна.");
        Add(ScriptNodeKind.Pause, "Пауза", "Приостановить текущую ветку на указанное время.");
        Add(ScriptNodeKind.WaitCondition, "Ожидание условия", "Ждать сравнения переменной; время задаёт предел ожидания.");
        Add(ScriptNodeKind.ClearBackgrounds, "Удалить все фоны", "Убрать изображения, стандартный фон и их анимации.");
        Add(ScriptNodeKind.ClearSprites, "Удалить все спрайты", "Убрать все спрайты и сбросить их перемещения и анимации.");
        Add(ScriptNodeKind.ConfigureDialogue, "Текстовое окно", "Положение, размеры, шрифт, цвета, прозрачность и текстура диалога.");
        Add(ScriptNodeKind.ConfigureButton, "Кнопка", "Внешний вид и положение игровых кнопок и вариантов выбора.");
        Add(ScriptNodeKind.SetDialogueSpeed, "Изменить скорость текста", "Установить скорость появления символов в репликах до следующей ручной настройки.");
        Add(ScriptNodeKind.SetHistorySize, "Размер истории", "Ограничить число реплик и выбранных ответов в игровом журнале.");
        Add(ScriptNodeKind.IncludeLua, "Подключить .lua", "Подключить внешний Lua-файл один раз за игровую сессию.");
        Add(ScriptNodeKind.IncludeCs, "Подключить .cs", "Скомпилировать и подключить C#-плагин проекта.");
        Add(ScriptNodeKind.CallVisualLua, "Вызвать VLua", "Выполнить указанный модуль Visual Lua при входе в блок.");
        Add(ScriptNodeKind.Script, "Скрипт", "Создать или открыть скрипт в настроенном внешнем редакторе; выполнять при входе в блок.");
        return entries.AsReadOnly();
    }

    /// <summary>Creates a block with runnable argument defaults; its ports still need connections.</summary>
    public static ScriptNode Create(ScriptNodeKind kind, string? category = null)
    {
        if (!Enum.IsDefined(kind) || kind == ScriptNodeKind.Condition) throw new ArgumentOutOfRangeException(nameof(kind), "Этот блок недоступен для создания.");
        if (category != null && !Definitions.Any(entry => entry.Kind == kind && entry.Group == category))
            throw new ArgumentException("Блок недоступен в выбранной группе.", nameof(category));
        return ScriptNodeFactory.Create(kind, category ?? Definitions.First(entry => entry.Kind == kind).Group);
    }

    /// <summary>The header color for an existing block.</summary>
    public static string ColorFor(ScriptNode node)
    {
        if (node.Kind == ScriptNodeKind.Comment && node.Category == "lua_raw") return "#000000";
        if (node.Lua?.Operation is { } operation) return LuaPalette.Groups.Single(g => g.Id == LuaCommands.Blocks[operation].Category).Color;
        var entry = node.Plugin == null ? Definitions.First(d => d.Kind == (node.Kind == ScriptNodeKind.Condition ? ScriptNodeKind.Branching : node.Kind)) : null;
        if (node.Kind is ScriptNodeKind.Start or ScriptNodeKind.End) return entry!.Color;
        string group = node.Category.Length > 0 ? node.Category : entry?.Group ?? "plugins";
        return PluginCatalog.Current?.ActivePalette?.Groups?.GetValueOrDefault(group) ?? node.Plugin?.Color ?? Groups.FirstOrDefault(g => g.Id == group)?.Color ?? entry?.Color ?? "#6B7280";
    }
}
