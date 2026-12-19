// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

/// <summary>Emits an API call. The host checks platform-specific video shortcuts when validating the node.</summary>
public static class SystemCallCompiler
{
    public static string Compile(GraphNodeData node)
    {
        var block = SystemCommands.All[node.Kind];
        var parameters = block.Parameters.AsEnumerable();
        if (node.Kind == ScriptNodeKind.ShowVideo)
            parameters = SystemCommands.VideoParameters(node.SystemArguments);
        var arguments = parameters.Select(key =>
        {
            var value = node.SystemArguments?.GetValueOrDefault(key) ?? SystemCommands.DefaultOperand(key);
            if (value.Value is { Length: > 16000 }) throw new ArgumentException("Аргумент блока длиннее 16 000 символов.");
            return LogicCompiler.Operand(value);
        });
        if (node.Kind == ScriptNodeKind.ShowVideo)
        {
            bool skip = SystemCommands.CanSkipVideo(node.SystemArguments);
            string key = SystemCommands.VideoKey(node.SystemArguments);
            if (!skip) arguments = arguments.Append("false");
            else if (key != "Escape")
                arguments = arguments.Append(LuaLiteral.Quote(key));
        }
        string call = LuaSystemFunctions.NamesById[node.Kind.ToString()] + "(" + string.Join(", ", arguments) + ")";
        if (block.Result == "") return call;
        if (!LuaSource.IsIdentifier(node.Variable) || node.Variable.Length > 80)
            throw new ArgumentException("Укажите корректное имя переменной результата.");
        string name = LuaLiteral.Quote(node.Variable);
        return block.Result == "list" ? $"kne_system_list({name}, {call})" : $"state[{name}] = {call}";
    }
}
