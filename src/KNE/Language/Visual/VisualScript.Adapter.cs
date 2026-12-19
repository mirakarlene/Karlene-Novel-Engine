// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;

namespace KNE;

public sealed partial class VisualScript
{
    /// <summary>Capture one independent revision without serializing editor objects.</summary>
    public GraphDocument ToGraphDocument()
    {
        ValidateStructure();
        var result = CaptureDraft();
        result.ValidateStructure();
        return result;
    }

    // The preview takes ownership of this detached revision before leaving the
    // dispatcher. Its worker performs normalization and validation on import.
    internal GraphDocument CaptureDraft()
    {
        var result = CopyHeader(this, new GraphDocument());
        result.Nodes = Nodes?.ConvertAll(node => node is null ? null! : CopyFields(node, new GraphNode
        {
            Trigger = node.Trigger?.ToData(),
            Character = node.Character?.ToData(),
            TextEffect = node.TextEffect?.ToData(),
            Ui = node.Ui?.ToData(),
            Options = node.Options?.ConvertAll(o => CopyOption(o, new GraphOption()))!
        }))!;
        SetShaderContext(result);
        return result;
    }

    /// <summary>Import a portable draft, including the host's additional validation in read order.</summary>
    public static VisualScript FromGraphDocument(GraphDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var result = CopyHeader(document, new VisualScript());
        result.Nodes = document.Nodes?.ConvertAll(node => node is null ? null! : CopyFields(node, new ScriptNode
        {
            Trigger = node.Trigger is null ? null : new(node.Trigger),
            Character = node.Character is null ? null : new(node.Character),
            TextEffect = node.TextEffect is null ? null : new(node.TextEffect),
            Ui = node.Ui is null ? null : new(node.Ui),
            Options = node.Options?.ConvertAll(o => CopyOption(o, new ScriptOption()))!
        }))!;
        result.NormalizeLoadedDraft();
        return result;
    }

    private static T CopyHeader<T>(GraphDocumentData source, T target) where T : GraphDocumentData
    {
        target.Version = source.Version;
        target.FunctionName = source.FunctionName;
        target.IsShader = source.IsShader;
        target.IsVisualLua = source.IsVisualLua;
        target.LuaTrailingSource = source.LuaTrailingSource;
        target.LuaEncoding = source.LuaEncoding;
        target.LuaComments = source.LuaComments is null ? null : [.. source.LuaComments];
        return target;
    }

    private static T CopyOption<T>(GraphOption source, T target) where T : GraphOption
    {
        if (source is null) return null!;
        target.Text = source.Text;
        target.Target = source.Target;
        target.Weight = source.Weight;
        target.Lock = source.Lock;
        return target;
    }

    // Only immutable settings can cross the snapshot boundary by reference.
    // In particular a plugin can mutate arbitrary descendants of its JSON parameters.
    private static T CopyFields<T>(GraphNodeData source, T target) where T : GraphNodeData
    {
        target.SuppressShadersUntilContainer = source.SuppressShadersUntilContainer;
        target.WaitForSubsystem = source.WaitForSubsystem;
        target.Id = source.Id;
        target.Kind = source.Kind;
        target.Category = source.Category;
        target.Lua = source.Lua;
        target.X = source.X;
        target.Y = source.Y;
        target.Width = source.Width;
        target.Height = source.Height;
        target.InitPriority = source.InitPriority;
        target.RevealFromStart = source.RevealFromStart;
        target.ReverseWords = source.ReverseWords;
        target.ReverseLetters = source.ReverseLetters;
        target.Speaker = source.Speaker;
        target.SpeakerId = source.SpeakerId;
        target.Narration = source.Narration;
        target.SpeakerColorOverride = source.SpeakerColorOverride;
        target.Skippable = source.Skippable;
        target.Animated = source.Animated;
        target.Input = source.Input;
        target.ChoiceSettings = source.ChoiceSettings;
        target.ChoicePlacement = source.ChoicePlacement;
        target.ChoiceTextAlignment = source.ChoiceTextAlignment;
        target.Text = source.Text;
        target.Path = source.Path;
        target.Position = source.Position;
        target.Loop = source.Loop;
        target.PreviewAnimation = source.PreviewAnimation;
        target.Variable = source.Variable;
        target.CompareVariable = source.CompareVariable;
        target.Value = source.Value;
        target.ValueKind = source.ValueKind;
        target.Comparison = source.Comparison;
        target.Duration = source.Duration;
        target.OffsetX = source.OffsetX;
        target.OffsetY = source.OffsetY;
        target.Amount = source.Amount;
        target.Minimum = source.Minimum;
        target.Maximum = source.Maximum;
        target.Channel = source.Channel;
        target.Target = source.Target;
        target.IterationKey = source.IterationKey;
        target.EndAction = source.EndAction;
        target.Opacity = source.Opacity;
        target.ScreenLayer = source.ScreenLayer;
        target.UiTarget = source.UiTarget;
        target.Next = source.Next;
        target.True = source.True;
        target.False = source.False;
        target.TargetInputs = source.TargetInputs == null ? null : new(source.TargetInputs);
        target.SystemArguments = source.SystemArguments == null ? null : new(source.SystemArguments, source.SystemArguments.Comparer);
        if (source.Plugin is { } plugin)
            target.Plugin = new()
            {
                BlockId = plugin.BlockId, Title = plugin.Title, Icon = plugin.Icon, Color = plugin.Color,
                Inputs = plugin.Inputs?.ToArray()!, Parameters = plugin.Parameters?.DeepClone().AsObject()!
            };
        if (source.Shader is { } shader)
            target.Shader = new()
            {
                Enabled = shader.Enabled, Name = shader.Name, Target = shader.Target, Screen = shader.Screen,
                Inputs = shader.Inputs == null ? null! : new(shader.Inputs, shader.Inputs.Comparer),
                Values = shader.Values == null ? null! : new(shader.Values, shader.Values.Comparer)
            };
        if (source.Calculation is { } calculation)
            target.Calculation = calculation with
            {
                Weights = calculation.Weights?.ToList()!,
                Steps = calculation.Steps?.ToList()!
            };
        if (source.Logic is { } logic)
            target.Logic = logic with { Condition = CopyCondition(logic.Condition, 0) };
        return target;
    }

    private static LogicCondition CopyCondition(LogicCondition source, int depth)
    {
        if (source == null) return null!;
        // Inactive fields may be supplied by a plugin and may even contain a cycle.
        if (depth > (JsonOptions.MaxDepth == 0 ? 64 : JsonOptions.MaxDepth)) throw new InvalidDataException("Слишком глубокая вложенность условий.");
        return source with { Children = source.Children?.ConvertAll(child => CopyCondition(child, depth + 1))! };
    }
}
