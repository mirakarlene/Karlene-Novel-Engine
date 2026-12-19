// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

/// <summary>Storage slot of an outgoing edge. Option labels come from the document.</summary>
public enum OutputSlot { Next, True, False, Option, Shader }

public readonly record struct CommandPort(OutputSlot Slot, string Label, int Index = 0);

/// <summary>Dynamic option ports followed by a fixed set of command exits.</summary>
public readonly struct CommandPorts
{
    // One descriptor per shape, shared by all nodes. No extra iterator per node
    // when the compiler walks the graph several times to validate and emit it.
    private static readonly CommandPort Next = new(OutputSlot.Next, "Далее");
    private static readonly CommandPort Body = new(OutputSlot.True, "Тело");
    private static readonly CommandPort Failure = new(OutputSlot.True, "Ошибка");
    private static readonly CommandPort Cancel = new(OutputSlot.False, "Отмена");
    private static readonly CommandPort Success = new(OutputSlot.Next, "Успех");
    private static readonly CommandPort[] Linear = [Next];
    private static readonly CommandPort[] Loop = [Body, Next];
    private static readonly CommandPort[] LuaIf = [new(OutputSlot.True, "Если"), new(OutputSlot.False, "Иначе"), Next];
    private static readonly CommandPort[] Branch = [new(OutputSlot.True, "Да"), new(OutputSlot.False, "Нет")];
    private static readonly CommandPort[] TryCatch = [Body, new(OutputSlot.False, "Ошибка"), Next];
    private static readonly CommandPort[] Switch = [new(OutputSlot.False, "По умолчанию"), Next];
    private static readonly CommandPort[] Input = [Success];
    private static readonly CommandPort[] InputError = [Success, Failure];
    private static readonly CommandPort[] InputCancel = [Success, Cancel];
    private static readonly CommandPort[] InputBoth = [Success, Failure, Cancel];

    private readonly int options;
    private readonly CommandPort[]? exits;

    private CommandPorts(CommandPort[] exits, int options = 0)
    {
        this.exits = exits;
        this.options = options;
    }

    public int Count => options + (exits?.Length ?? 0);

    public CommandPort this[int index]
    {
        get
        {
            if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
            return index < options ? new(OutputSlot.Option, "", index) : exits![index - options];
        }
    }

    public static CommandPorts Outputs(ScriptNodeKind kind, int optionCount, TextInputSettings? input = null,
        string? luaOperation = null, bool shaderInvocation = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(optionCount);
        if (kind == ScriptNodeKind.LuaBlock && luaOperation != null && LuaCommands.Blocks.TryGetValue(luaOperation, out var lua))
            return new(lua.Shape == LuaBlockShape.If ? LuaIf : lua.HasBody ? Loop : Linear);
        if (ShaderCommands.IsShader(kind) && !shaderInvocation)
            return new(ShaderCommands.OutputPorts(kind));
        if (SystemCommands.EndsSession(kind)) return default;
        return kind switch
        {
            ScriptNodeKind.End or ScriptNodeKind.GotoScene or ScriptNodeKind.SendFlow or ScriptNodeKind.Comment
                or ScriptNodeKind.Initialization => default,
            ScriptNodeKind.TextInput when input is { BranchOnResult: true } =>
                (input.HasErrorOutput, input.HasCancelOutput) switch
                {
                    (true, true) => new(InputBoth),
                    (true, false) => new(InputError),
                    (false, true) => new(InputCancel),
                    _ => new(Input)
                },
            ScriptNodeKind.Plugin or ScriptNodeKind.Choice or ScriptNodeKind.TimedChoice or ScriptNodeKind.RandomBranch
                => new([], optionCount),
            ScriptNodeKind.Switch => new(Switch, optionCount),
            ScriptNodeKind.Parallel or ScriptNodeKind.Async => new(Linear, optionCount),
            ScriptNodeKind.Condition or ScriptNodeKind.Branching or ScriptNodeKind.CompareVariables
                or ScriptNodeKind.CompoundCondition or ScriptNodeKind.CheckFlag => new(Branch),
            ScriptNodeKind.While or ScriptNodeKind.ForEach => new(Loop),
            ScriptNodeKind.TryCatch => new(TryCatch),
            _ => new(Linear)
        };
    }
}
