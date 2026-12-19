// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

public sealed record CommandOption
{
    public string Text { get; init; } = "";
    public double Weight { get; init; } = 1;
}

/// <summary>Initial arguments for a new command. Deserialization must retain legacy defaults instead.</summary>
public sealed class CommandDefaults
{
    public const int MaximumHistory = 1000;
    public const int MaximumDialogueSpeed = 120;
    public const string DialogueSpeedError = "Скорость текста должна быть целым числом от 0 до 120 символов в секунду.";
    public const int DialogueSpeed = 40;
    public const int HistoryLimit = 100;

    public LogicSettings? Logic { get; }
    public ShaderNodeSettings? Shader { get; }
    public CalculationSettings? Calculation { get; }
    public TriggerData? Trigger { get; }
    public CharacterData? Character { get; }
    public TextEffectData? TextEffect { get; }
    public TextInputSettings? Input { get; }
    public ChoiceSettings? ChoiceSettings { get; }
    public ChoicePlacement? ChoicePlacement { get; }
    public GameplayStyleData? Ui { get; }
    public string SpeakerId { get; } = "";
    public string Text { get; } = "";
    public string Path { get; } = "";
    public string Variable { get; } = "score";
    public string Value { get; } = "0";
    public ScriptValueKind ValueKind { get; } = ScriptValueKind.Number;
    public double Duration { get; } = 1;
    public double Amount { get; } = 1;
    public string Channel { get; } = "music";
    public string Target { get; } = "sprite";
    public ScriptEndAction EndAction { get; }
    public string UiTarget { get; } = "dialogue";
    public IReadOnlyList<CommandOption> Options { get; } = [];

    public CommandDefaults(ScriptNodeKind kind)
    {
        if (CommandCatalog.IsLogic(kind)) Logic = new() { A = kind == ScriptNodeKind.CopyVariable ? new("variable", "score") : new() };
        if (kind == ScriptNodeKind.Anchor) Text = "Якорь";
        if (kind == ScriptNodeKind.SendFlow) Target = "";
        if (kind == ScriptNodeKind.RemoveLayerShaders) Target = "background";
        if (ShaderCommands.IsShader(kind)) Shader = new ShaderNodeSettings();
        if (CommandCatalog.IsCalculation(kind))
        {
            Calculation = new CalculationSettings();
            if (kind is ScriptNodeKind.Increment or ScriptNodeKind.Decrement) Calculation = Calculation with { A = Variable };
            if (kind == ScriptNodeKind.Clamp) Calculation = Calculation with { B = "0", C = "100" };
            if (kind == ScriptNodeKind.Remap) Calculation = Calculation with { B = "0", C = "1", D = "0", T = "100" };
        }
        if (TriggerData.Events.TryGetValue(kind, out var trigger))
            Trigger = new TriggerData
            {
                Kind = trigger,
                Button = "save",
                Keys = kind switch { ScriptNodeKind.TriggerCombination => "Ctrl+E", ScriptNodeKind.TriggerSequence => "Up, Up, Down, Down, Left, Right, Left, Right, B, A", _ => "E" }
            };

        if (kind is ScriptNodeKind.Dialogue or ScriptNodeKind.AutoDialogue or ScriptNodeKind.EffectDialogue or ScriptNodeKind.ReverseDialogue) Text = "Новая реплика";
        if (kind == ScriptNodeKind.TextInput) Input = new TextInputSettings { Prompt = "Введите ответ:" };
        if (kind is ScriptNodeKind.RegisterCharacter or ScriptNodeKind.UpdateCharacter) Character = new();
        if (kind == ScriptNodeKind.SetSpeaker) SpeakerId = "character";
        if (kind == ScriptNodeKind.EffectDialogue) TextEffect = new TextEffectData();
        if (kind == ScriptNodeKind.ClearText) Duration = .5;
        if (kind == ScriptNodeKind.AutoDialogue) Duration = 2;
        if (kind == ScriptNodeKind.SetDialogueSpeed) Amount = DialogueSpeed;
        if (kind == ScriptNodeKind.SetHistorySize) Amount = HistoryLimit;
        if (kind == ScriptNodeKind.ConsoleWrite) Text = "Сообщение";
        if (kind == ScriptNodeKind.RandomBranch) Options = [new() { Text = "Ветка 1", Weight = 60 }, new() { Text = "Ветка 2", Weight = 40 }];
        if (kind == ScriptNodeKind.Comment) Text = "Комментарий автора";
        if (kind == ScriptNodeKind.Title) Text = "Новый титр";
        if (kind == ScriptNodeKind.TimedChoice) ChoiceSettings = new ChoiceSettings();
        if (kind is ScriptNodeKind.Choice or ScriptNodeKind.TimedChoice)
        {
            Text = "Выберите вариант";
            ChoicePlacement = KNE.ChoicePlacement.AboveCenter;
            Options = [new() { Text = "Да" }, new() { Text = "Нет" }];
        }
        if (kind == ScriptNodeKind.Switch) Options = [new() { Text = "0" }, new() { Text = "1" }];
        if (kind is ScriptNodeKind.Parallel or ScriptNodeKind.Async) { Options = [new() { Text = "Ветка 1" }, new() { Text = "Ветка 2" }]; Variable = "task"; }
        if (kind == ScriptNodeKind.Join) Variable = "task";
        if (kind is ScriptNodeKind.SetFlag or ScriptNodeKind.CheckFlag) { ValueKind = ScriptValueKind.Boolean; Value = "true"; Variable = "flag"; }
        if (kind == ScriptNodeKind.ForEach) { Variable = "item"; Path = "items"; }
        if (kind == ScriptNodeKind.TryCatch) Variable = "last_error";
        if (kind == ScriptNodeKind.WaitCondition) Duration = 30;
        if (kind == ScriptNodeKind.Animation) { Text = "pulse"; Amount = 1.06; }
        if (kind == ScriptNodeKind.Flash) Value = "#FFFFFFFF";
        if (kind == ScriptNodeKind.Camera) Amount = 1;
        if (kind == ScriptNodeKind.Shake) Amount = 12;
        if (kind is ScriptNodeKind.Sound or ScriptNodeKind.StopSound) Channel = "sfx";
        if (kind == ScriptNodeKind.Voice) Channel = "voice";
        if (kind == ScriptNodeKind.End) EndAction = ScriptEndAction.Menu;
        if (kind is ScriptNodeKind.ConfigureDialogue or ScriptNodeKind.ConfigureButton)
        {
            UiTarget = kind == ScriptNodeKind.ConfigureDialogue ? "dialogue" : "save";
            Ui = GameplayStyleData.DefaultsFor(UiTarget);
        }
    }
}
