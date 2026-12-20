// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json.Serialization;

namespace KNE;

public sealed class GraphNode : GraphNodeData
{
    /// <summary>Event subscription parameters for trigger roots.</summary>
    [JsonPropertyOrder(9)]
    public TriggerData? Trigger { get; set; }

    /// <summary>Registration parameters; registration does not display a sprite.</summary>
    [JsonPropertyOrder(26)]
    public CharacterData? Character { get; set; }

    /// <summary>Per-letter dialogue animation parameters.</summary>
    [JsonPropertyOrder(29)]
    public TextEffectData? TextEffect { get; set; }

    /// <summary>Typed gameplay appearance; null retains target defaults.</summary>
    [JsonPropertyOrder(57)]
    public GameplayStyleData? Ui { get; set; }

    /// <summary>Ordered answers and destinations for a choice block.</summary>
    [JsonPropertyOrder(61)]
    public List<GraphOption> Options { get; set; } = [];

    protected override IReadOnlyList<GraphOption> Answers => Options;
    protected override void ClearAnswers() => Options?.Clear();
    protected override void ValidateCharacter() => Character?.ValidateData(CheckColor);
    protected override void ValidateEffect() => TextEffect?.ValidateData(CheckColor);
    protected override void ValidateTrigger() => Trigger?.ValidateData(CheckKey, CheckKey, CheckKey);
    protected override void ValidateStyle() => Ui?.ValidateData(CheckColor, null);

    // Check portable bounds here. The host resolves the full WPF color and key grammars.
    private static void CheckColor(string color)
    {
        if (string.IsNullOrWhiteSpace(color) || color.Length > 40) throw new ArgumentException("Нужен цвет текста.");
    }

    private static string CheckKey(string key) =>
        !string.IsNullOrWhiteSpace(key) ? key : throw new ArgumentException("Укажите клавишу.");
}

/// <summary>A choice label and the destination for its one-based runtime answer.</summary>
public class GraphOption
{
    /// <summary>Optional state predicate and disabled-option presentation.</summary>
    public OptionLockSettings? Lock { get; set; }
    /// <summary>Answer shown to the player.</summary>
    public string Text { get; set; } = "";

    /// <summary>Relative nonnegative probability weight for a random branch.</summary>
    public double Weight { get; set; } = 1;

    /// <summary>Block to execute when this answer is selected.</summary>
    public string? Target { get; set; }
}

// The explicit positions keep the v1 JSON byte order across the two concrete node types.
// Positions belonging to host-specific settings are filled by GraphNode or ScriptNode.
public abstract partial class GraphNodeData
{
    protected abstract IReadOnlyList<GraphOption> Answers { get; }
    protected abstract void ClearAnswers();
    internal void DetachOptions() => ClearAnswers();
    protected virtual string DiagnosticTitle => Kind.ToString();
    protected abstract void ValidateCharacter();
    protected abstract void ValidateEffect();
    protected abstract void ValidateTrigger();
    protected abstract void ValidateStyle();
    protected virtual void ValidateVideoShortcut(string key) { }

    /// <summary>Custom plugin identity and structured parameters.</summary>
    [JsonPropertyOrder(1)]
    public PluginNodeSettings? Plugin { get; set; }
    /// <summary>Optional destination input indices per output. Missing entries use input zero.</summary>
    [JsonPropertyOrder(2)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<int, int>? TargetInputs { get; set; }
    /// <summary>Returns the destination input selected for an outgoing flow.</summary>
    public int TargetInput(int output) => TargetInputs?.GetValueOrDefault(output) ?? 0;
    [JsonIgnore] protected internal bool ShaderInvocation { get; set; }
    /// <summary>Hides effects until this execution flow reaches another shader container.</summary>
    [JsonPropertyOrder(3)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool SuppressShadersUntilContainer { get; set; }
    /// <summary>Shader-only values and input connections.</summary>
    [JsonPropertyOrder(4)]
    public ShaderNodeSettings? Shader { get; set; }

    /// <summary>Read a shader argument, falling back to the catalog for values omitted from older drafts.</summary>
    public double ShaderValue(string key) =>
        Shader != null && Shader.Values.TryGetValue(key, out double value)
            ? value : ShaderCommands.Parameters(Kind).First(p => p.Key == key).Default;
    /// <summary>Operands, weighted rows, or reusable named formula steps.</summary>
    [JsonPropertyOrder(5)]
    public CalculationSettings? Calculation { get; set; }
    [JsonPropertyOrder(6)]
    public LogicSettings? Logic { get; set; }
    /// <summary>Typed arguments of a Meta and System block.</summary>
    [JsonPropertyOrder(7)]
    public Dictionary<string, LogicOperand>? SystemArguments { get; set; }
    /// <summary>Event block: connected blocks await the event; disconnected roots register an independent handler.</summary>
    [JsonIgnore] public bool IsTrigger => TriggerData.Events.ContainsKey(Kind);
    /// <summary>Wait for a subsystem; false spawns it as a background task.</summary>
    [JsonPropertyOrder(8)]
    public bool WaitForSubsystem { get; set; } = true;
    /// <summary>Stable document-local identifier used by connections and generated Lua.</summary>
    [JsonPropertyOrder(10)]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>The command represented by this block.</summary>
    [JsonPropertyOrder(11)]
    public ScriptNodeKind Kind { get; set; }

    /// <summary>Catalog group selected by the author; empty keeps the legacy group mapping.</summary>
    [JsonPropertyOrder(12)]
    public string Category { get; set; } = "";
    [JsonPropertyOrder(13)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public LuaBlockSettings? Lua { get; set; }

    /// <summary>Horizontal canvas position in unscaled device-independent pixels.</summary>
    [JsonPropertyOrder(14)]
    public double X { get; set; }

    /// <summary>Vertical canvas position in unscaled device-independent pixels.</summary>
    [JsonPropertyOrder(15)]
    public double Y { get; set; }

    /// <summary>Authored card width in device-independent pixels; old graphs retain their original width.</summary>
    [JsonPropertyOrder(16)]
    public double Width { get; set; } = 210;

    /// <summary>Authored card height, or null for a height fitted to the block's ports.</summary>
    [JsonPropertyOrder(17)]
    public double? Height { get; set; }

    /// <summary>Dialogue speaker; an empty string means narration.</summary>
    [JsonPropertyOrder(18)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int InitPriority { get; set; }
    [JsonPropertyOrder(19)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool RevealFromStart { get; set; }
    [JsonPropertyOrder(20)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ReverseWords { get; set; }
    [JsonPropertyOrder(21)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ReverseLetters { get; set; }
    [JsonPropertyOrder(22)]
    public string Speaker { get; set; } = "";

    /// <summary>Explicit character profile reference; empty uses the manual speaker.</summary>
    [JsonPropertyOrder(23)]
    public string SpeakerId { get; set; } = "";
    /// <summary>Explicit narration bypasses an inherited default speaker.</summary>
    [JsonPropertyOrder(24)]
    public bool Narration { get; set; }
    /// <summary>Optional color of this line's speaker name.</summary>
    [JsonPropertyOrder(25)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SpeakerColorOverride { get; set; }
    /// <summary>Whether the player may skip a timed dialogue or text pause.</summary>
    [JsonPropertyOrder(27)]
    public bool Skippable { get; set; } = true;
    /// <summary>Whether text clearing uses an erasing animation.</summary>
    [JsonPropertyOrder(28)]
    public bool Animated { get; set; }

    /// <summary>Player input configuration; null retains the new-block defaults.</summary>
    [JsonPropertyOrder(30)]
    public TextInputSettings? Input { get; set; }

    /// <summary>Countdown configuration for a timed choice.</summary>
    [JsonPropertyOrder(31)]
    public ChoiceSettings? ChoiceSettings { get; set; }
    /// <summary>Null preserves the layout of choices authored before placement was configurable.</summary>
    [JsonPropertyOrder(32)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ChoicePlacement? ChoicePlacement { get; set; }
    /// <summary>Null preserves the alignment of choices authored before this setting.</summary>
    [JsonPropertyOrder(33)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ChoiceTextAlignment? ChoiceTextAlignment { get; set; }

    /// <summary>Dialogue text or the question displayed by a choice.</summary>
    [JsonPropertyOrder(34)]
    public string Text { get; set; } = "";

    /// <summary>Resource path or target function name for a transition. Empty backgrounds clear the scene.</summary>
    [JsonPropertyOrder(35)]
    public string Path { get; set; } = "";

    /// <summary>Character placement: left, center, or right.</summary>
    [JsonPropertyOrder(36)]
    public string Position { get; set; } = "center";

    /// <summary>Whether a music block repeats its track.</summary>
    [JsonPropertyOrder(37)]
    public bool Loop { get; set; } = true;

    /// <summary>Play the project's visual animations when this block is selected in the editor.</summary>
    [JsonPropertyOrder(38)]
    public bool PreviewAnimation { get; set; }

    /// <summary>Flat key in the runtime state table.</summary>
    [JsonPropertyOrder(39)]
    public string Variable { get; set; } = "score";
    /// <summary>Second state key used by a variable-to-variable logic condition.</summary>
    [JsonPropertyOrder(40)]
    public string CompareVariable { get; set; } = "other";

    /// <summary>Literal text, interpreted according to ValueKind.</summary>
    [JsonPropertyOrder(41)]
    public string Value { get; set; } = "0";

    /// <summary>The type of an assignment or comparison literal.</summary>
    [JsonPropertyOrder(42)]
    public ScriptValueKind ValueKind { get; set; } = ScriptValueKind.Number;

    /// <summary>Operator used by condition blocks.</summary>
    [JsonPropertyOrder(43)]
    public ScriptComparison Comparison { get; set; }

    /// <summary>Seconds for an effect, pause, timer, or condition timeout.</summary>
    [JsonPropertyOrder(44)]
    public double Duration { get; set; } = 1;
    /// <summary>Horizontal movement or camera offset in logical game pixels.</summary>
    [JsonPropertyOrder(45)]
    public double OffsetX { get; set; }
    /// <summary>Vertical movement or camera offset in logical game pixels.</summary>
    [JsonPropertyOrder(46)]
    public double OffsetY { get; set; }
    /// <summary>Effect intensity, camera zoom, or audio volume.</summary>
    [JsonPropertyOrder(47)]
    public double Amount { get; set; } = 1;
    /// <summary>Inclusive random range minimum.</summary>
    [JsonPropertyOrder(48)]
    public double Minimum { get; set; }
    /// <summary>Inclusive random range maximum.</summary>
    [JsonPropertyOrder(49)]
    public double Maximum { get; set; } = 100;
    /// <summary>Audio channel: music, sfx, voice, or ambient.</summary>
    [JsonPropertyOrder(50)]
    public string Channel { get; set; } = "music";
    /// <summary>Visual effect target: background or sprite.</summary>
    [JsonPropertyOrder(51)]
    public string Target { get; set; } = "sprite";
    /// <summary>State key receiving the current ForEach array index.</summary>
    [JsonPropertyOrder(52)]
    public string IterationKey { get; set; } = "index";
    /// <summary>Return from the current graph/body, open menu/screen, or close the game.</summary>
    [JsonPropertyOrder(53)]
    public ScriptEndAction EndAction { get; set; }
    /// <summary>Transparency of a shown screen, from 0 to 1.</summary>
    [JsonPropertyOrder(54)]
    public double Opacity { get; set; } = 1;
    /// <summary>Screen drawing layer: main or overlay.</summary>
    [JsonPropertyOrder(55)]
    public string ScreenLayer { get; set; } = "overlay";
    /// <summary>Named gameplay control affected by a UI configuration.</summary>
    [JsonPropertyOrder(56)]
    public string UiTarget { get; set; } = "dialogue";

    /// <summary>Destination of a command's single continuation port.</summary>
    [JsonPropertyOrder(58)]
    public string? Next { get; set; }

    /// <summary>Destination when a condition is satisfied.</summary>
    [JsonPropertyOrder(59)]
    public string? True { get; set; }

    /// <summary>Destination when a condition is not satisfied.</summary>
    [JsonPropertyOrder(60)]
    public string? False { get; set; }


    /// <summary>Returns ordered ports, including unconnected ports in an unfinished draft.</summary>
    /// <returns>Labels and optional destination identifiers in display order.</returns>
    public IEnumerable<(string Label, string? Target)> Outputs()
    {
        var ports = Ports();
        for (int i = 0; i < ports.Count; i++)
        {
            var port = ports[i];
            yield return (port.Slot == OutputSlot.Option ? Answers[port.Index].Text : port.Label, OutputTarget(port));
        }
    }

    internal string? OutputTarget(CommandPort port) => port.Slot switch
    {
        OutputSlot.Option => Answers[port.Index].Target,
        OutputSlot.True => True,
        OutputSlot.False => False,
        OutputSlot.Shader => null,
        _ => Next
    };

    public CommandPorts Ports() =>
        CommandPorts.Outputs(Kind, Answers?.Count ?? 0, Input, Lua?.Operation, ShaderInvocation);

    /// <summary>Connects or disconnects a port by its displayed index.</summary>
    /// <param name="index">Zero-based output port index.</param>
    /// <param name="target">Destination identifier, or null to disconnect.</param>
    public void SetOutput(int index, string? target, int input = 0)
    {
        var port = Ports()[index];
        if (input is < 0 or >= 20) throw new ArgumentOutOfRangeException(nameof(input));
        if (target != null && input > 0) (TargetInputs ??= [])[index] = input;
        else TargetInputs?.Remove(index);
        switch (port.Slot)
        {
            case OutputSlot.Option: Answers[port.Index].Target = target; break;
            case OutputSlot.True: True = target; break;
            case OutputSlot.False: False = target; break;
            // Shader data connections live on the receiving node. Retain the legacy Next assignment.
            default: Next = target; break;
        }
    }
}
