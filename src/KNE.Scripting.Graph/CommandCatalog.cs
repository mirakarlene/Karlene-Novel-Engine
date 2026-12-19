// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

/// <summary>Stable scene categories. Palette order, colors and installed plugins are host concerns.</summary>
public static class CommandCatalog
{
    public static bool IsLogic(ScriptNodeKind kind) => kind >= ScriptNodeKind.CreateList && kind <= ScriptNodeKind.ResetVariable;
    public static bool IsCalculation(ScriptNodeKind kind) => kind is >= ScriptNodeKind.Arithmetic and <= ScriptNodeKind.Formula;

    // Drafts can retain any known category even after a command changes groups.
    private static readonly HashSet<string> Categories = Enum.GetValues<ScriptNodeKind>()
        .Select(Category).OfType<string>().ToHashSet(StringComparer.Ordinal);

    public static bool IsCategory(string category) => Categories.Contains(category);

    public static string? Category(ScriptNodeKind kind) => kind switch
    {
        ScriptNodeKind.Start or
        ScriptNodeKind.End => "terminals",
        ScriptNodeKind.RemoveLayerShaders or
        ScriptNodeKind.RemoveAllShaders => "shaders",
        ScriptNodeKind.Dialogue or
        ScriptNodeKind.TextInput or
        ScriptNodeKind.Choice or
        ScriptNodeKind.TimedChoice or
        ScriptNodeKind.Branching or
        ScriptNodeKind.Comment or
        ScriptNodeKind.Title or
        ScriptNodeKind.RegisterCharacter or
        ScriptNodeKind.UpdateCharacter or
        ScriptNodeKind.SetSpeaker or
        ScriptNodeKind.ResetSpeakers or
        ScriptNodeKind.TextPause or
        ScriptNodeKind.ClearText or
        ScriptNodeKind.AutoDialogue or
        ScriptNodeKind.RandomBranch or
        ScriptNodeKind.EffectDialogue or
        ScriptNodeKind.ReverseDialogue => "narrative",
        ScriptNodeKind.GotoScene or
        ScriptNodeKind.CallScene or
        ScriptNodeKind.Anchor or
        ScriptNodeKind.SendFlow or
        ScriptNodeKind.ConditionalGoto or
        ScriptNodeKind.Subsystem => "flows",
        ScriptNodeKind.CompareVariables or
        ScriptNodeKind.SetVariable or
        ScriptNodeKind.Switch or
        ScriptNodeKind.While or
        ScriptNodeKind.ForEach or
        ScriptNodeKind.TryCatch or
        ScriptNodeKind.SetFlag or
        ScriptNodeKind.CheckFlag or
        ScriptNodeKind.Random => "logic",
        ScriptNodeKind.ConsoleWrite or
        ScriptNodeKind.Initialization => "meta_system",
        ScriptNodeKind.Background or
        ScriptNodeKind.HideBackground or
        ScriptNodeKind.Character or
        ScriptNodeKind.HideCharacter or
        ScriptNodeKind.MoveBackground or
        ScriptNodeKind.MoveCharacter or
        ScriptNodeKind.Animation or
        ScriptNodeKind.Shake or
        ScriptNodeKind.Flash or
        ScriptNodeKind.Camera or
        ScriptNodeKind.ShowScreen or
        ScriptNodeKind.ClearBackgrounds or
        ScriptNodeKind.ClearSprites => "visual",
        ScriptNodeKind.AudioChannel or
        ScriptNodeKind.Music or
        ScriptNodeKind.StopMusic or
        ScriptNodeKind.Sound or
        ScriptNodeKind.StopSound or
        ScriptNodeKind.Voice or
        ScriptNodeKind.MasterVolume => "audio",
        ScriptNodeKind.Parallel or
        ScriptNodeKind.Async or
        ScriptNodeKind.Join or
        ScriptNodeKind.Timer or
        ScriptNodeKind.Pause or
        ScriptNodeKind.WaitCondition => "async",
        ScriptNodeKind.ConfigureDialogue or
        ScriptNodeKind.ConfigureButton or
        ScriptNodeKind.SetDialogueSpeed or
        ScriptNodeKind.SetHistorySize => "configurations",
        ScriptNodeKind.IncludeLua or
        ScriptNodeKind.IncludeCs or
        ScriptNodeKind.CallVisualLua or
        ScriptNodeKind.Script => "plugins",
        ScriptNodeKind.ShowVideo => "visual",
        _ when IsLogic(kind) => "logic",
        _ when IsCalculation(kind) => "calculations",
        _ when ShaderCommands.IsShader(kind) => "shaders",
        _ when TriggerData.Events.ContainsKey(kind) => "triggers",
        _ when SystemCommands.All.ContainsKey(kind) => "meta_system",
        // Condition is read-only legacy syntax. Lua and plugin groups come from their own descriptors.
        _ => null
    };
}
