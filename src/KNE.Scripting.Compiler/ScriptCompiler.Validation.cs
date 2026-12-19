// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

public partial class ScriptCompiler
{
    protected virtual string Title(GraphNode node) => node.Kind.ToString();
    protected virtual bool IsKeyCombination(string keys) => keys.Contains('+');
    protected virtual bool IsFlashColor(string value) => !string.IsNullOrWhiteSpace(value);

    private void Fail(GraphNode node, string message) =>
        throw new InvalidDataException($"Блок «{Title(node)}» ({node.Id}): {message}.");

    private void RequireKey(GraphNode node, string value)
    {
        if (value.Length is < 1 or > 80 || !value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') || char.IsAsciiDigit(value[0]))
            Fail(node, "имя переменной: латинские буквы, цифры и _, без цифры в начале");
    }

    private void ValidateCommand(GraphNode node)
    {
        if (SystemCommands.All.ContainsKey(node.Kind))
        {
            try { _ = SystemCallCompiler.Compile(node); }
            catch (ArgumentException error) { Fail(node, error.Message); }
        }
        if (LogicCompiler.IsLogic(node.Kind))
        {
            try { _ = LogicCompiler.Compile(node.Kind, node.Logic ?? new(), node.Variable); }
            catch (ArgumentException error) { Fail(node, error.Message); }
        }
        if (CalculationCompiler.IsCalculation(node.Kind))
        {
            try { _ = CalculationCompiler.Compile(node.Kind, node.Calculation ?? new CalculationSettings(), node.Variable); }
            catch (ArgumentException error) { Fail(node, error.Message); }
        }
        if (node.Kind == ScriptNodeKind.Subsystem && (string.IsNullOrWhiteSpace(node.Path) || !ScriptPaths.IsVisualPath(node.Path))) Fail(node, "подсистема должна ссылаться на файл .knegraph");
        if (node.IsTrigger)
        {
            if (node.Trigger == null) Fail(node, "настройте событие триггера");
            string expected = TriggerData.Events[node.Kind];
            if (node.Trigger!.Kind != expected) Fail(node, "тип события не соответствует блоку триггера");
            if (node.Kind == ScriptNodeKind.TriggerKey && IsKeyCombination(node.Trigger.Keys)) Fail(node, "для сочетания используйте «При комбинации нажатий»");
        }
        if (node.Kind == ScriptNodeKind.RegisterCharacter && node.Character == null) Fail(node, "задайте профиль персонажа");
        if (node.Kind == ScriptNodeKind.UpdateCharacter && node.Character == null) Fail(node, "задайте новый профиль с ID существующего персонажа");
        if (node.Kind == ScriptNodeKind.SetSpeaker && string.IsNullOrWhiteSpace(node.SpeakerId)) Fail(node, "выберите ID зарегистрированного персонажа");
        if (node.Kind == ScriptNodeKind.CompareVariables) RequireKey(node, node.CompareVariable);
        if (node.Kind == ScriptNodeKind.RandomBranch && node.Next != null) Fail(node, "у случайной ветки нет общего продолжения: соедините каждый выход отдельно");
        if (node.Kind == ScriptNodeKind.ConfigureButton && (node.UiTarget == "dialogue" || !GameplayStyleData.SupportsTarget(node.UiTarget)))
            Fail(node, "выберите игровую кнопку: choice, save, load, auto_save, pause, rollback или history");
        if (node.Kind == ScriptNodeKind.SetHistorySize && (!double.IsFinite(node.Amount) || node.Amount is < 0 or > CommandDefaults.MaximumHistory || node.Amount != Math.Truncate(node.Amount)))
            Fail(node, $"укажите целое число записей от 0 до {CommandDefaults.MaximumHistory}");
        if (node.Kind == ScriptNodeKind.SetDialogueSpeed && (node.Amount is < 0 or > CommandDefaults.MaximumDialogueSpeed || node.Amount != Math.Truncate(node.Amount)))
            Fail(node, CommandDefaults.DialogueSpeedError);
        if (node.Kind == ScriptNodeKind.ShowScreen && (node.Opacity < 0 || node.Opacity > 1 || node.ScreenLayer is not ("main" or "overlay")))
            Fail(node, "прозрачность должна быть от 0 до 1, слой — main или overlay");
        if (node.Kind == ScriptNodeKind.ShaderContainer && !ScriptPaths.IsShaderPath(node.Path)) Fail(node, "выберите файл .kneshader");
        if (node.Kind == ScriptNodeKind.RemoveLayerShaders && (node.Target is not ("scene" or "background" or "sprite" or "ui" or "screen") || node.Target == "screen" && (string.IsNullOrWhiteSpace(node.Path) || node.Path.Length > 128))) Fail(node, "выберите слой и укажите название экрана для цели «Экран»");
        if (node.Kind == ScriptNodeKind.CallVisualLua && !ScriptPaths.IsVisualLuaPath(node.Path)) Fail(node, "выберите модуль .vlua");
        if (node.Kind is ScriptNodeKind.IncludeLua or ScriptNodeKind.IncludeCs or ScriptNodeKind.Script)
        {
            string extension = Path.GetExtension(node.Path).ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(node.Path) || (node.Kind == ScriptNodeKind.IncludeLua && extension != ".lua") ||
                (node.Kind == ScriptNodeKind.IncludeCs && extension != ".cs") ||
                (node.Kind == ScriptNodeKind.Script && extension is not (".lua" or ".krl" or ".cs")))
                Fail(node, "выберите файл .lua / .cs, для скрипта также доступен .krl");
        }
        if (node.Kind is ScriptNodeKind.Choice or ScriptNodeKind.TimedChoice && node.Options.Count == 0)
            Fail(node, "укажите от 1 до 20 вариантов ответа");
        if (node.Kind is ScriptNodeKind.Switch or ScriptNodeKind.Parallel or ScriptNodeKind.Async or ScriptNodeKind.RandomBranch &&
            (node.Options.Count == 0 || node.Options.Any(o => string.IsNullOrWhiteSpace(o.Text))))
            Fail(node, "укажите от 1 до 20 непустых вариантов выбора или ветвей");
        if (node.Kind == ScriptNodeKind.TimedChoice)
        {
            try { (node.ChoiceSettings ?? new ChoiceSettings()).Validate(node.Options.Count); }
            catch (ArgumentException error) { Fail(node, error.Message); }
        }
        if (node.Kind is ScriptNodeKind.Condition or ScriptNodeKind.ConditionalGoto or ScriptNodeKind.Branching or ScriptNodeKind.CompareVariables or ScriptNodeKind.SetVariable or ScriptNodeKind.Switch or ScriptNodeKind.While or
            ScriptNodeKind.ForEach or ScriptNodeKind.TryCatch or ScriptNodeKind.SetFlag or ScriptNodeKind.CheckFlag or ScriptNodeKind.Random or
            ScriptNodeKind.Async or ScriptNodeKind.Join or ScriptNodeKind.WaitCondition) RequireKey(node, node.Variable);
        if (node.Kind is ScriptNodeKind.Condition or ScriptNodeKind.Branching or ScriptNodeKind.ConditionalGoto or ScriptNodeKind.SetVariable or ScriptNodeKind.While or ScriptNodeKind.WaitCondition)
        {
            _ = Literal(node);
            if (node.Kind != ScriptNodeKind.SetVariable && node.Comparison is not (ScriptComparison.Equal or ScriptComparison.NotEqual) && node.ValueKind != ScriptValueKind.Number)
                Fail(node, "сравнения >, <, >=, <= требуют числового значения");
        }
        if (node.Kind is ScriptNodeKind.SetFlag or ScriptNodeKind.CheckFlag) _ = FlagLiteral(node);
        if (node.Kind == ScriptNodeKind.CheckFlag && node.Comparison is not (ScriptComparison.Equal or ScriptComparison.NotEqual))
            Fail(node, "флаги поддерживают только равенство и неравенство");
        if (node.Kind == ScriptNodeKind.Switch)
        {
            var values = node.Options.Select(o => CaseLiteral(node, o.Text)).ToArray();
            if (values.Distinct(StringComparer.Ordinal).Count() != values.Length) Fail(node, "значения Case должны быть уникальны");
        }
        if (node.Kind == ScriptNodeKind.ForEach)
        {
            RequireKey(node, node.Path); RequireKey(node, node.IterationKey);
            if (node.Variable == node.IterationKey || node.Variable == node.Path || node.IterationKey == node.Path)
                Fail(node, "массив, элемент и индекс For Each требуют разных имён");
        }
        if (node.Kind == ScriptNodeKind.Random && string.IsNullOrWhiteSpace(node.Logic?.List) && node.Minimum > node.Maximum) Fail(node, "минимум случайного диапазона не должен превышать максимум");
        if (node.Duration is < 0 or > 3600) Fail(node, "длительность должна быть от 0 до 3600 секунд");
        if (node.Kind is ScriptNodeKind.AudioChannel or ScriptNodeKind.StopSound or ScriptNodeKind.Sound or ScriptNodeKind.Music && node.Channel is not ("music" or "sfx" or "voice" or "ambient"))
            Fail(node, "канал аудио: music, sfx, voice или ambient");
        if (node.Kind is ScriptNodeKind.MasterVolume or ScriptNodeKind.AudioChannel && node.Amount is < 0 or > 1)
            Fail(node, "громкость должна быть от 0 до 1");
        if (node.Kind == ScriptNodeKind.Camera && node.Amount is < .05 or > 20) Fail(node, "масштаб камеры должен быть от 0.05 до 20");
        if (node.Kind == ScriptNodeKind.Shake && node.Amount is < 0 or > 500) Fail(node, "сила тряски должна быть от 0 до 500");
        if (node.Kind is ScriptNodeKind.Shake or ScriptNodeKind.Flash && node.Duration > 60) Fail(node, "длительность вспышки или тряски должна быть не больше 60 секунд");
        if (node.Kind is ScriptNodeKind.MoveBackground or ScriptNodeKind.MoveCharacter or ScriptNodeKind.Camera &&
            (Math.Abs(node.OffsetX) > 100000 || Math.Abs(node.OffsetY) > 100000)) Fail(node, "смещения должны быть от −100000 до 100000");
        if (node.Kind == ScriptNodeKind.Animation && node.Amount is < 0 or > 360) Fail(node, "сила анимации должна быть от 0 до 360");
        if (node.Kind == ScriptNodeKind.Title && node.Text.Length > 10000) Fail(node, "титр допускает не больше 10000 символов");
        if (node.Kind == ScriptNodeKind.Flash)
        {
            try
            {
                if (!IsFlashColor(node.Value))
                    Fail(node, "укажите корректный цвет вспышки, например #FFFFFF");
            }
            catch (Exception error) when (error is FormatException or NotSupportedException or ArgumentException)
            { Fail(node, "укажите корректный цвет вспышки, например #FFFFFF"); }
        }
        if (node.Kind == ScriptNodeKind.Animation && node.Target is not ("background" or "sprite")) Fail(node, "цель анимации: background или sprite");
        if (node.Kind == ScriptNodeKind.Animation && node.Text is not ("fade_in" or "fade_out" or "pulse" or "rotate" or "none"))
            Fail(node, "анимация: fade_in, fade_out, pulse, rotate или none");
        if (node.Kind is ScriptNodeKind.Character or ScriptNodeKind.Music or ScriptNodeKind.Sound or ScriptNodeKind.Voice && string.IsNullOrWhiteSpace(node.Path))
            Fail(node, "укажите путь к ресурсу");
        if (node.Kind == ScriptNodeKind.End && node.EndAction == ScriptEndAction.Screen)
            if (string.IsNullOrWhiteSpace(node.Path)) Fail(node, "укажите идентификатор экрана");
        if (node.Kind is ScriptNodeKind.GotoScene or ScriptNodeKind.CallScene or ScriptNodeKind.ConditionalGoto)
        {
            if (string.IsNullOrWhiteSpace(node.Path)) Fail(node, "укажите имя функции");
            if (!LuaSource.IsIdentifier(node.Path)) Fail(node, "цель перехода должна быть именем функции, например chapter, без пути к файлу");
        }
        if (node.Kind == ScriptNodeKind.GotoScene && node.Next != null) Fail(node, "у постоянного перехода нет продолжения в этой сцене");
        if (node.Kind == ScriptNodeKind.Anchor && (string.IsNullOrWhiteSpace(node.Text) || node.Text.Length > 160)) Fail(node, "задайте имя якоря длиной до 160 символов");
        if (node.Kind == ScriptNodeKind.SendFlow && node.Next != null) Fail(node, "у отправки потока нет обычного продолжения");
        if (node.Kind == ScriptNodeKind.Character && node.Position is not ("left" or "center" or "right")) Fail(node, "позиция персонажа: left, center или right");
    }
}
