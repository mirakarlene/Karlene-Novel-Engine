// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KNE;

/// <summary>Versioned source document for a visual scene. Layout is independent of execution order.</summary>
public sealed partial class VisualScript : GraphDocumentData
{
    internal int BlockCapacity => DocumentCapacity;

    // The host keeps its original mutable list. The shared validator reads it directly.
    [JsonPropertyOrder(1)] public List<ScriptNode> Nodes { get; set; } = [];
    protected override IReadOnlyList<GraphNodeData> Commands => Nodes;
    public static JsonSerializerOptions JsonOptions => SerializerOptions;

    /// <summary>Validate and write a draft without requiring a complete execution flow.</summary>
    public string Serialize() => Write();

    /// <summary>Creates a connected, runnable scene suitable for a new document.</summary>
    /// <returns>A scene with start, dialogue, and end blocks.</returns>
    public static VisualScript Create() => new()
    {
        Nodes =
        [
            new() { Id = "start", Kind = ScriptNodeKind.Start, X = 40, Y = 60, Next = "dialogue" },
            new()
            {
                Id = "dialogue", Kind = ScriptNodeKind.Dialogue, X = 330, Y = 60, Text = "Добро пожаловать!",
                Next = "end"
            },
            new() { Id = "end", Kind = ScriptNodeKind.End, X = 620, Y = 60 }
        ]
    };

    /// <summary>Reads a document, rejecting unknown versions and malformed structural data.</summary>
    /// <param name="json">The source document in JSON format.</param>
    /// <returns>A structurally valid graph, which may still be an unfinished draft.</returns>
    public static VisualScript Parse(string json) => Read<VisualScript>(json);

    /// <summary>Validates the graph and generates its named Lua function using the KNE API.</summary>
    /// <returns>Lua source for a complete, acyclic scene.</returns>
    public string Compile(bool editorPreview = false, bool subsystem = false) => IsVisualLua ? VisualLua.Compile(this) :
        IsShader ? throw new InvalidDataException("Шейдер нельзя выполнять как сценарий Lua.") : CompileCore(editorPreview, subsystem);

    private static string Literal(ScriptNode node)
    {
        if (node.ValueKind == ScriptValueKind.String) return Quote(node.Value);
        if (node.ValueKind == ScriptValueKind.Boolean && bool.TryParse(node.Value, out bool boolean))
            return boolean ? "true" : "false";
        if (node.ValueKind == ScriptValueKind.Number &&
            double.TryParse(node.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) &&
            double.IsFinite(number))
            return number.ToString("R", CultureInfo.InvariantCulture);
        Fail(node, "значение должно быть конечным числом (точка — разделитель) или true/false для логического типа");
        return "";
    }

    // Escape bytes that Lua treats specially; JSON escaping is not Lua escaping (e.g. \uXXXX).
    internal static string Quote(string value)
    {
        var result = new StringBuilder("\"");
        foreach (char c in value)
        {
            if (c is '\\' or '"') result.Append('\\').Append(c);
            else if (char.IsControl(c))
                result.Append('\\').Append(((int)c).ToString("D3", CultureInfo.InvariantCulture));
            else result.Append(c);
        }

        return result.Append('"').ToString();
    }

    private static void Fail(ScriptNode node, string message) =>
        throw new InvalidDataException($"Блок «{node.Title}» ({node.Id}): {message}.");
}

/// <summary>An editable command and its explicitly ordered output ports.</summary>
public sealed class ScriptNode : GraphNodeData
{
    /// <summary>Event subscription parameters for trigger roots.</summary>
    [JsonPropertyOrder(9)]
    public TriggerSettings? Trigger { get; set; }

    /// <summary>Registration parameters; registration does not display a sprite.</summary>
    [JsonPropertyOrder(26)]
    public CharacterProfile? Character { get; set; }

    /// <summary>Per-letter dialogue animation parameters.</summary>
    [JsonPropertyOrder(29)]
    public TextEffectSettings? TextEffect { get; set; }

    /// <summary>Typed gameplay appearance; null retains target defaults.</summary>
    [JsonPropertyOrder(57)]
    public GameplayUiStyle? Ui { get; set; }

    /// <summary>Ordered answers and destinations for a choice block.</summary>
    [JsonPropertyOrder(61)]
    public List<ScriptOption> Options { get; set; } = [];

    protected override IReadOnlyList<GraphOption> Answers => Options;
    protected override void ClearAnswers() => Options?.Clear();
    internal bool IsShaderInvocation { get => ShaderInvocation; set => ShaderInvocation = value; }
    protected override string DiagnosticTitle => Title;
    protected override void ValidateCharacter() => Character?.Validate();
    protected override void ValidateEffect() => TextEffect?.Validate();
    protected override void ValidateTrigger() => Trigger?.Validate();
    protected override void ValidateStyle() => Ui?.Validate();
    protected override void ValidateVideoShortcut(string key) => _ = VideoSkipShortcut.Parse(key);

    /// <summary>The user-facing Russian name of this command.</summary>
    [JsonIgnore]
    public string Title => Kind == ScriptNodeKind.Plugin ? Plugin?.Title ?? "Блок плагина" : Kind switch
    {
        ScriptNodeKind.RemoveLayerShaders => "Удалить шейдер с слоя", ScriptNodeKind.RemoveAllShaders => "Удалить все шейдеры",
        ScriptNodeKind.LuaBlock when Lua?.Operation is { } operation && VisualLuaCatalog.Blocks.TryGetValue(operation, out var lua) => LuaCaptions.Titles[lua.Id],
        _ when ShaderLibrary.IsShader(Kind) => Kind == ScriptNodeKind.ShaderContainer && Path.Length > 0 ? System.IO.Path.GetFileName(Path) : ShaderLibrary.Get(Kind).Title,
        ScriptNodeKind.Start => "Начало", ScriptNodeKind.Dialogue => "Реплика", ScriptNodeKind.Choice => "Выбор", ScriptNodeKind.TimedChoice => "Выбор с таймером",
        _ when LogicCompiler.IsLogic(Kind) => LogicCompiler.Label(Kind),
        _ when SystemBlocks.All.TryGetValue(Kind, out var system) => system.Title,
        ScriptNodeKind.Condition => "Условие (значение, прежний формат)", ScriptNodeKind.Branching => "Ветвление", ScriptNodeKind.CompareVariables => "Условие", ScriptNodeKind.SetVariable => "Переменная",
        ScriptNodeKind.Subsystem => Path.Length == 0 ? "Подсистема" : System.IO.Path.GetFileName(Path),
        _ when TriggerBlocks.All.TryGetValue(Kind, out var trigger) => trigger.Title,
        ScriptNodeKind.Background => "Фон",
        ScriptNodeKind.Character => "Спрайт", ScriptNodeKind.HideCharacter => "Скрыть спрайт",
        ScriptNodeKind.Music => "Музыка",
        ScriptNodeKind.StopMusic => "Остановить музыку", ScriptNodeKind.Sound => "Звук",
        ScriptNodeKind.GotoScene => "Перейти на сцену", ScriptNodeKind.CallScene => "Вызвать сцену",
        ScriptNodeKind.Anchor => "Якорь", ScriptNodeKind.SendFlow => "Отправить поток", ScriptNodeKind.ConditionalGoto => "Условный переход",
        ScriptNodeKind.Comment => "Комментарий", ScriptNodeKind.Title => "Титр", ScriptNodeKind.Switch => "Switch / Case",
        ScriptNodeKind.While => "Цикл While", ScriptNodeKind.ForEach => "Цикл For Each", ScriptNodeKind.TryCatch => "Try / Catch",
        ScriptNodeKind.SetFlag => "Установить флаг", ScriptNodeKind.CheckFlag => "Проверить флаг", ScriptNodeKind.Random => "Случайное значение",
        ScriptNodeKind.HideBackground => "Скрыть фон", ScriptNodeKind.MoveBackground => "Передвижение фона", ScriptNodeKind.MoveCharacter => "Передвижение спрайта",
        ScriptNodeKind.Animation => "Анимация", ScriptNodeKind.Shake => "Тряска экрана", ScriptNodeKind.Flash => "Вспышка экрана",
        ScriptNodeKind.Camera => "Камера", ScriptNodeKind.ShowScreen => "Показать экран", ScriptNodeKind.AudioChannel => "Канал аудио",
        ScriptNodeKind.StopSound => "Остановить звук", ScriptNodeKind.Voice => "Озвучка", ScriptNodeKind.MasterVolume => "Общая громкость",
        ScriptNodeKind.Parallel => "Параллель", ScriptNodeKind.Async => "Асинхронность", ScriptNodeKind.Join => "Join",
        ScriptNodeKind.Timer => "Таймер", ScriptNodeKind.Pause => "Пауза", ScriptNodeKind.WaitCondition => "Ожидание условия",
        ScriptNodeKind.IncludeLua => "Подключить .lua", ScriptNodeKind.IncludeCs => "Подключить .cs", ScriptNodeKind.Script => "Скрипт", ScriptNodeKind.CallVisualLua => "Вызвать VLua",
        ScriptNodeKind.ConfigureDialogue => "Настроить текстовое окно", ScriptNodeKind.ConfigureButton => "Настроить кнопку",
        ScriptNodeKind.SetDialogueSpeed => "Изменить скорость текста",
        ScriptNodeKind.SetHistorySize => "Размер истории",
        ScriptNodeKind.ClearBackgrounds => "Удалить все фоны", ScriptNodeKind.ClearSprites => "Удалить все спрайты",
        ScriptNodeKind.RegisterCharacter => "Персонаж", ScriptNodeKind.UpdateCharacter => "Изменить персонажа",
        ScriptNodeKind.SetSpeaker => "Установить спикера", ScriptNodeKind.ResetSpeakers => "Сбросить спикеров", ScriptNodeKind.TextPause => "Пауза в тексте",
        ScriptNodeKind.ClearText => "Очистить текст", ScriptNodeKind.AutoDialogue => "Авто-пропуск",
        ScriptNodeKind.ConsoleWrite => "Запись в консоль", ScriptNodeKind.RandomBranch => "Случайная ветка",
        ScriptNodeKind.EffectDialogue => "Реплика с эффектом", ScriptNodeKind.TextInput => "Ввод текста",
        ScriptNodeKind.ReverseDialogue => "Обратная реплика", ScriptNodeKind.Initialization => "Инициализация",
        ScriptNodeKind.Arithmetic => "Арифметика", ScriptNodeKind.Modulo => "Остаток от деления", ScriptNodeKind.Increment => "Инкремент", ScriptNodeKind.Decrement => "Декремент",
        ScriptNodeKind.Pow => "Степень", ScriptNodeKind.Sqrt => "Корень", ScriptNodeKind.Trigonometry => "Тригонометрия", ScriptNodeKind.Absolute => "Модуль числа",
        ScriptNodeKind.Clamp => "Ограничитель", ScriptNodeKind.Round => "Округление", ScriptNodeKind.Floor => "Floor", ScriptNodeKind.Ceil => "Ceil", ScriptNodeKind.Lerp => "Линейная интерполяция",
        ScriptNodeKind.Remap => "Переназначение диапазона", ScriptNodeKind.WeightedRandom => "Продвинутая случайность", ScriptNodeKind.Constant => "Константа", ScriptNodeKind.Formula => "Формула", _ => "Конец"
    };
}

/// <summary>A choice label and the destination for its one-based runtime answer.</summary>
public sealed class ScriptOption : GraphOption { }
