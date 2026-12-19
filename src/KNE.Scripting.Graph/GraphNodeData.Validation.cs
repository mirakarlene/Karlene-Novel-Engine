// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

public abstract partial class GraphNodeData
{
    internal void Fail(string message) =>
        throw new InvalidDataException($"Блок «{DiagnosticTitle}» ({Id}): {message}.");

    // Keep host-dependent checks interleaved with structural checks. A second pass
    // would report a later malformed node before an earlier invalid command.
    internal void ValidateStructure(bool isVisualLua, bool isShader)
    {
        if (!Enum.IsDefined(Kind) || !Enum.IsDefined(ValueKind) || !Enum.IsDefined(Comparison) || !Enum.IsDefined(EndAction))
            throw new InvalidDataException("Неизвестный тип блока, значения или сравнения.");
        if (Kind == ScriptNodeKind.Initialization && (InitPriority is < -10000 or > 10000 ||
            Next != null || True != null || False != null || Answers?.Count > 0))
            Fail("приоритет от −10000 до 10000, блок без соединений");
        if (!double.IsFinite(X) || !double.IsFinite(Y) || Math.Abs(X) > 1_000_000_000 ||
            Math.Abs(Y) > 1_000_000_000)
            throw new InvalidDataException("Координаты блока должны быть конечными числами от −1000000000 до 1000000000.");
        if (!double.IsFinite(Width) || Width is < 160 or > 4096 ||
            Height is { } height && (!double.IsFinite(height) || height is < 100 or > 4096))
            Fail("размер блока: ширина от 160 до 4096, высота от 100 до 4096");
        if (Answers == null || Answers.Count > 20 || Answers.Any(o => o == null || o.Text == null))
            throw new InvalidDataException("У выбора должно быть не более 20 вариантов.");
        if (TargetInputs?.Any(p => p.Key < 0 || p.Key >= Ports().Count || p.Value is < 0 or >= 20) == true)
            Fail("некорректный индекс целевого входа");
        if (Text == null || Speaker == null || Path == null || Variable == null ||
            Value == null || CompareVariable == null || Position == null || Channel == null || Target == null || IterationKey == null || Category == null || ScreenLayer == null || UiTarget == null || SpeakerId == null)
            throw new InvalidDataException("Свойства блока не должны содержать null.");
        bool luaComment = isVisualLua && Kind == ScriptNodeKind.Comment && Category == "lua_raw";
        if (!luaComment && Kind is not (ScriptNodeKind.Plugin or ScriptNodeKind.LuaBlock) && Category.Length != 0 && !CommandCatalog.IsCategory(Category))
            throw new InvalidDataException("Неизвестная группа блока.");
        if (isVisualLua && !luaComment && Kind is not (ScriptNodeKind.Start or ScriptNodeKind.LuaBlock) || !isVisualLua && (Kind == ScriptNodeKind.LuaBlock || Lua != null))
            Fail("блоки Lua доступны только в .vlua");
        if (Kind == ScriptNodeKind.LuaBlock && (Lua is not { Code: not null, Otherwise: not null, Close: not null } lua ||
            string.IsNullOrEmpty(lua.Operation) || !LuaCommands.Blocks.TryGetValue(lua.Operation, out var spec) || spec.Category != Category ||
            (long)lua.Code.Length + lua.Otherwise.Length + lua.Close.Length > 8 * 1024 * 1024 ||
            !spec.HasBody && True != null || spec.Shape != LuaBlockShape.If && (False != null || lua.ElseIf)))
            Fail("неверные поля или порты блока Visual Lua");
        if (!ShaderCommands.CanPlace(Kind, isShader)) throw new InvalidDataException("Блоки «Шейдеры» размещаются только в .kneshader, кроме контейнера; игровые блоки — в .knegraph.");
        if (ShaderCommands.IsShader(Kind)) ValidateShader();
        // Draft validation also runs during dirty checks. Avoid two temporary arrays per node.
        if (!double.IsFinite(Duration) || !double.IsFinite(OffsetX) || !double.IsFinite(OffsetY) ||
            !double.IsFinite(Amount) || !double.IsFinite(Minimum) || !double.IsFinite(Maximum) || !double.IsFinite(Opacity))
            throw new InvalidDataException("Числовые свойства блока должны быть конечными.");
        if (Text.Length > 16000 || Speaker.Length > 16000 || Path.Length > 16000 || Value.Length > 16000)
            throw new InvalidDataException("Свойство блока слишком длинное (максимум 16000 символов).");
        if (Answers.Any(option => !double.IsFinite(option.Weight) || option.Weight < 0))
            Fail("вес ветки должен быть конечным неотрицательным числом");
        try
        {
            if (Kind == ScriptNodeKind.Plugin)
            {
                if (Plugin == null) throw new ArgumentException("Отсутствуют метаданные блока плагина.");
                Plugin.Validate();
                if (Answers.Any(p => string.IsNullOrWhiteSpace(p.Text) || p.Text.Length > 80) || Answers.Select(p => p.Text).Distinct().Count() != Answers.Count) throw new ArgumentException("Некорректные выходные порты блока плагина.");
            }
            ValidateCharacter();
            ValidateEffect();
            Input?.Validate();
            ValidateTrigger();
            if (CommandCatalog.IsCalculation(Kind)) CalculationRules.Bind(Kind, Calculation ?? new(), Variable);
            if (CommandCatalog.IsLogic(Kind)) LogicRules.Bind(Kind, Logic ?? new(), Variable);
            if (SystemCommands.All.ContainsKey(Kind)) ValidateSystemArguments();
            ChoiceSettings?.Validate();
            if (ChoicePlacement is { } placement && !Enum.IsDefined(placement)) throw new ArgumentException("Неизвестное расположение ответов.");
            if (ChoiceTextAlignment is { } alignment && !Enum.IsDefined(alignment)) throw new ArgumentException("Неизвестное центрирование текста ответа.");
            foreach (var option in Answers) option.Lock?.Validate();
        }
        catch (ArgumentException error) { Fail(error.Message); }
        if (SpeakerId.Length > 0 && (SpeakerId.Length > 128 || !LuaSource.IsIdentifier(SpeakerId)))
            Fail("ID персонажа: латинские буквы, цифры и _, без цифры в начале");
        if (!string.IsNullOrWhiteSpace(SpeakerColorOverride) && !InlineText.TryParseRgbColor(SpeakerColorOverride, out _))
            Fail("цвет имени: укажите #RRGGBB или rgb(0–255,0–255,0–255)");
        if (Kind == ScriptNodeKind.RandomBranch && (Answers.Count < 1 || !Answers.Any(option => option.Weight > 0)))
            Fail("случайная ветка требует от 1 до 20 выходов и хотя бы один положительный вес");
        try { ValidateStyle(); }
        catch (ArgumentException error) { Fail(error.Message); }
    }

    private void ValidateShader()
    {
        var settings = Shader ?? throw new InvalidDataException("У шейдерного блока отсутствуют параметры.");
        if (settings.Inputs == null || settings.Values == null || settings.Name == null || settings.Screen == null || settings.Target is not ("scene" or "background" or "sprite" or "ui" or "screen")) throw new InvalidDataException("Некорректные параметры шейдера.");
        if (settings.Name.Length > 80 || settings.Screen.Length > 128 || settings.Inputs.Any(entry => !ShaderCommands.Inputs(Kind).Contains(entry.Key) || entry.Value == null || string.IsNullOrEmpty(entry.Value.Node) || entry.Value.Output is < 0 or > 3)) throw new InvalidDataException("Некорректный вход шейдера.");
        foreach (var pair in settings.Values)
        {
            var parameter = ShaderCommands.Parameters(Kind).FirstOrDefault(value => value.Key == pair.Key);
            if (parameter == null || !double.IsFinite(pair.Value) || pair.Value < parameter.Min || pair.Value > parameter.Max) throw new InvalidDataException("Недопустимый параметр шейдера: " + pair.Key);
            if (pair.Key is "quality" or "columns" or "rows" or "levels" && pair.Value != Math.Truncate(pair.Value)) throw new InvalidDataException("Параметр " + pair.Key + " должен быть целым числом.");
        }
        double ShaderValue(string key) => settings.Values.TryGetValue(key, out double value) ? value : ShaderCommands.Parameters(Kind).First(p => p.Key == key).Default;
        if (Kind == ScriptNodeKind.ShaderFloat && ShaderValue("max") <= ShaderValue("min")) throw new InvalidDataException("Максимум слайдера должен быть больше минимума.");
        if (Kind == ScriptNodeKind.ShaderFloat && (ShaderValue("x") < ShaderValue("min") || ShaderValue("x") > ShaderValue("max"))) throw new InvalidDataException("Значение внешнего Float должно находиться в диапазоне слайдера.");
    }

    private void ValidateSystemArguments()
    {
        var block = SystemCommands.All[Kind];
        var parameters = block.Parameters;
        if (Kind == ScriptNodeKind.ShowVideo)
        {
            parameters = SystemCommands.VideoParameters(SystemArguments);
            // The old compiler validated the shortcut before enumerating its deferred arguments.
            if (SystemCommands.CanSkipVideo(SystemArguments) && SystemCommands.VideoKey(SystemArguments) is not "Escape")
                ValidateVideoShortcut(SystemCommands.VideoKey(SystemArguments));
        }
        foreach (string key in parameters)
        {
            var value = SystemArguments?.GetValueOrDefault(key) ?? SystemCommands.DefaultOperand(key);
            if (value.Value is { Length: > 16000 }) throw new ArgumentException("Аргумент блока длиннее 16 000 символов.");
            LogicRules.ValidateOperand(value);
        }
        if (block.Result.Length != 0 && (!LuaSource.IsIdentifier(Variable) || Variable.Length > 80))
            throw new ArgumentException("Укажите корректное имя переменной результата.");
    }
}
