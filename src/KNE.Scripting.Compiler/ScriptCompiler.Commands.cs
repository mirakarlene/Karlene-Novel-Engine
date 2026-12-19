// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Globalization;
using static KNE.LuaLiteral;

namespace KNE;

public partial class ScriptCompiler
{
    private string Literal(GraphNode node)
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

    private string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private string Command(GraphNode node) => node.Kind switch
    {
        _ when SystemCommands.All.ContainsKey(node.Kind) => SystemCallCompiler.Compile(node),
        _ when LogicCompiler.IsLogic(node.Kind) && node.Kind != ScriptNodeKind.CompoundCondition => LogicCompiler.Compile(node.Kind, node.Logic ?? new(), node.Variable),
        _ when CalculationCompiler.IsCalculation(node.Kind) => CalculationCompiler.Compile(node.Kind, node.Calculation ?? new CalculationSettings(), node.Variable),
        ScriptNodeKind.Dialogue or ScriptNodeKind.AutoDialogue or ScriptNodeKind.EffectDialogue or ScriptNodeKind.ReverseDialogue => DialogueCommand(node),
        ScriptNodeKind.RegisterCharacter => $"register_character({Quote(System.Text.Json.JsonSerializer.Serialize(node.Character ?? new CharacterData(), CommandJson))})",
        ScriptNodeKind.UpdateCharacter => $"update_character({Quote(System.Text.Json.JsonSerializer.Serialize(node.Character ?? new CharacterData(), CommandJson))})",
        ScriptNodeKind.SetSpeaker => $"set_speaker({Quote(node.SpeakerId)})",
        ScriptNodeKind.ResetSpeakers => "reset_speakers()",
        ScriptNodeKind.TextPause => $"text_pause({Number(node.Duration)}, {(node.Skippable ? "true" : "false")})",
        ScriptNodeKind.ClearText => $"clear_text({(node.Animated ? "true" : "false")}, {Number(node.Duration)})",
        ScriptNodeKind.ConsoleWrite => $"console_write({Quote(node.Text)})",
        ScriptNodeKind.SetVariable => $"state[{Quote(node.Variable)}] = {Literal(node)}",
        ScriptNodeKind.SetFlag => $"state[{Quote(node.Variable)}] = {FlagLiteral(node)}",
        ScriptNodeKind.Random => RandomCommand(node),
        ScriptNodeKind.Background => $"background({(node.Path.Length == 0 ? "nil" : Quote(node.Path))})",
        ScriptNodeKind.HideBackground => "hide_background()",
        ScriptNodeKind.Character => $"show_character({Quote(node.Path)}, {Quote(node.Position)})",
        ScriptNodeKind.HideCharacter => "hide_character()",
        ScriptNodeKind.Music => $"play_audio({Quote(node.Channel)}, {Quote(node.Path)}, {(node.Loop ? "true" : "false")})",
        ScriptNodeKind.StopMusic => "stop_music()",
        ScriptNodeKind.Sound => $"play_audio({Quote(node.Channel == "music" && node.Category.Length == 0 ? "sfx" : node.Channel)}, {Quote(node.Path)}, false)",
        ScriptNodeKind.StopSound => $"stop_audio({Quote(node.Channel)})",
        ScriptNodeKind.Voice => $"play_audio('voice', {Quote(node.Path)}, false)",
        ScriptNodeKind.AudioChannel => $"set_audio_channel({Quote(node.Channel)}, {Number(node.Amount)}, {(node.Loop ? "true" : "false")})",
        ScriptNodeKind.MasterVolume => $"set_master_volume({Number(node.Amount)})",
        ScriptNodeKind.GotoScene => $"goto_scene({Quote(node.Path)})",
        ScriptNodeKind.CallScene => $"call_scene({Quote(node.Path)})",
        ScriptNodeKind.ConditionalGoto => $"if {Comparison(node)} then goto_scene({Quote(node.Path)}) end",
        ScriptNodeKind.Anchor => "",
        ScriptNodeKind.Subsystem => $"kne_subsystem({Quote(node.Path)}, {(node.WaitForSubsystem ? "true" : "false")})",
        ScriptNodeKind.Title => $"show_title({Quote(node.Text)})",
        ScriptNodeKind.MoveBackground => $"move_visual('background', {Number(node.OffsetX)}, {Number(node.OffsetY)}, {Number(node.Duration)})",
        ScriptNodeKind.MoveCharacter => $"move_visual('sprite', {Number(node.OffsetX)}, {Number(node.OffsetY)}, {Number(node.Duration)})",
        ScriptNodeKind.Animation => $"animate_visual({Quote(node.Target)}, {Quote(node.Text)}, {Number(node.Duration)}, {Number(node.Amount)})",
        ScriptNodeKind.Shake => $"screen_shake({Number(node.Amount)}, {Number(node.Duration)})",
        ScriptNodeKind.Flash => $"screen_flash({Quote(node.Value)}, {Number(node.Duration)})",
        ScriptNodeKind.Camera => $"camera({Number(node.Amount)}, {Number(node.OffsetX)}, {Number(node.OffsetY)}, {Number(node.Duration)})",
        ScriptNodeKind.ShowScreen => $"show_screen({Quote(node.Path)}, {Number(node.Opacity)}, {Quote(node.ScreenLayer)})",
        ScriptNodeKind.ClearBackgrounds => "clear_backgrounds()",
        ScriptNodeKind.ClearSprites => "clear_sprites()",
        ScriptNodeKind.IncludeLua => $"include_lua({Quote(node.Path)})",
        ScriptNodeKind.IncludeCs => $"include_cs({Quote(node.Path)})",
        ScriptNodeKind.ShaderContainer => $"apply_shader({Quote(node.Path)}, {(node.Shader?.Enabled == false ? "false" : "true")})",
        ScriptNodeKind.RemoveLayerShaders => $"clear_layer_shaders({Quote(node.Target)}, {Quote(node.Path)}, {(node.SuppressShadersUntilContainer ? "true" : "false")})",
        ScriptNodeKind.RemoveAllShaders => $"clear_shaders({(node.SuppressShadersUntilContainer ? "true" : "false")})",
        ScriptNodeKind.Script => $"run_script({Quote(node.Path)})",
        ScriptNodeKind.CallVisualLua => $"call_vlua({Quote(node.Path)})",
        ScriptNodeKind.ConfigureDialogue or ScriptNodeKind.ConfigureButton => $"configure_ui({Quote(node.Kind == ScriptNodeKind.ConfigureDialogue ? "dialogue" : node.UiTarget)}, {Quote(System.Text.Json.JsonSerializer.Serialize(node.Ui ?? GameplayStyleData.DefaultsFor(node.Kind == ScriptNodeKind.ConfigureDialogue ? "dialogue" : node.UiTarget), CommandJson))})",
        ScriptNodeKind.SetDialogueSpeed => $"set_text_speed({Number(node.Amount)})",
        ScriptNodeKind.SetHistorySize => $"set_history_size({Number(node.Amount)})",
        ScriptNodeKind.Join => $"kne_join(state[{Quote(node.Variable)}])",
        ScriptNodeKind.Timer or ScriptNodeKind.Pause => $"kne_pause({Number(node.Duration)})",
        ScriptNodeKind.WaitCondition => $"kne_wait_condition(function() return {Comparison(node)} end, {Number(node.Duration)})",
        ScriptNodeKind.End when node.EndAction != ScriptEndAction.Return => $"clear_shaders(false); kne_end({Quote(node.EndAction.ToString().ToLowerInvariant())}, {Quote(node.Path)})",
        ScriptNodeKind.End => "clear_shaders(false)",
        _ => ""
    };

    private string DialogueCommand(GraphNode node)
    {
        string speaker = node.Speaker.Length == 0 ? "nil" : Quote(node.Speaker);
        string? nameColor = string.IsNullOrWhiteSpace(node.SpeakerColorOverride) ? null : node.SpeakerColorOverride;
        if (node.Kind == ScriptNodeKind.Dialogue && node.SpeakerId.Length == 0 && !node.Narration && nameColor == null) return $"d({speaker}, {Quote(node.Text)})";
        string profile = node.SpeakerId.Length == 0 ? "nil" : Quote(node.SpeakerId);
        string effect = node.Kind == ScriptNodeKind.EffectDialogue
            ? Quote(System.Text.Json.JsonSerializer.Serialize(node.TextEffect ?? new TextEffectData(), CommandJson)) : "nil";
        string narration = node.Narration ? "true" : "false";
        string? reverse = node.Kind == ScriptNodeKind.ReverseDialogue
            ? Number((node.RevealFromStart ? 0 : 1) | (node.ReverseWords ? 2 : 0) | (node.ReverseLetters ? 4 : 0)) : null;
        string options = nameColor != null ? $", {narration}, {reverse ?? "nil"}, {Quote(nameColor)}" :
            reverse != null ? $", {narration}, {reverse}" : node.Narration ? ", true" : "";
        return $"kne_say({speaker}, {Quote(node.Text)}, {profile}, {effect}, {(node.Kind == ScriptNodeKind.AutoDialogue ? Number(node.Duration) : "nil")}, {(node.Skippable ? "true" : "false")}{options})";
    }

    private string Comparison(GraphNode node)
    {
        if (node.Kind == ScriptNodeKind.CompoundCondition) return LogicCompiler.CompileCondition((node.Logic ?? new()).Condition);
        string op = node.Comparison switch
        {
            ScriptComparison.Equal => "==", ScriptComparison.NotEqual => "~=", ScriptComparison.Greater => ">",
            ScriptComparison.Less => "<", ScriptComparison.GreaterOrEqual => ">=", _ => "<="
        };
        return $"state[{Quote(node.Variable)}] {op} {(node.Kind == ScriptNodeKind.CompareVariables ? $"state[{Quote(node.CompareVariable)}]" : node.Kind == ScriptNodeKind.CheckFlag ? FlagLiteral(node) : Literal(node))}";
    }

    private string RandomCommand(GraphNode node)
    {
        if (!string.IsNullOrWhiteSpace(node.Logic?.List)) return LogicCompiler.Compile(ScriptNodeKind.ListRandom, node.Logic, node.Variable);
        string low = Number(node.Minimum), high = Number(node.Maximum);
        if (node.Minimum == node.Maximum) return $"state[{Quote(node.Variable)}] = {low}";
        if (Math.Truncate(node.Minimum) == node.Minimum && Math.Truncate(node.Maximum) == node.Maximum &&
            Math.Abs(node.Minimum) <= 9007199254740991 && Math.Abs(node.Maximum) <= 9007199254740991)
            return $"state[{Quote(node.Variable)}] = math.random({low}, {high})";
        // Weighted interpolation stays finite even when high-low overflows a double.
        return $"local __kne_random = math.random(); state[{Quote(node.Variable)}] = {low} * (1 - __kne_random) + {high} * __kne_random";
    }

    private string FlagLiteral(GraphNode node)
    {
        if (bool.TryParse(node.Value, out bool value)) return value ? "true" : "false";
        Fail(node, "значение флага должно быть true/false");
        return "false";
    }

    private string CaseLiteral(GraphNode node, string value) => Literal(new GraphNode
        { Id = node.Id, Kind = node.Kind, ValueKind = node.ValueKind, Value = value });
}
