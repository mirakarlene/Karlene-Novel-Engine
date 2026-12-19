// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using static KNE.LuaLiteral;

namespace KNE;

/// <summary>Generated Lua and the one-based runtime marker line of each emitted node.</summary>
public sealed record ScriptCompilation(string Source, IReadOnlyDictionary<string, int> NodeLines);

/// <summary>Compiles a detached scene revision. Host extensions supply platform diagnostics only.</summary>
public partial class ScriptCompiler
{
    // Commands are a wire format read by the runtime. In particular enums are
    // numeric here, unlike the named values in a saved graph.
    private static readonly JsonSerializerOptions CommandJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public ScriptCompilation Compile(GraphDocument graph, bool editorPreview = false, bool subsystem = false)
    {
        ArgumentNullException.ThrowIfNull(graph);
        graph.ValidateStructure();
        return CompileValidated(graph, editorPreview, subsystem);
    }

    /// <summary>For hosts that already validated their typed revision before detaching it.</summary>
    protected ScriptCompilation CompileValidated(GraphDocument graph, bool editorPreview, bool subsystem)
    {
        if (graph.IsShader) throw new InvalidDataException("Шейдер нельзя выполнять как сценарий Lua.");
        if (graph.IsVisualLua) throw new InvalidDataException("Для .vlua используйте преобразователь Visual Lua.");
        var nodes = graph.Nodes;
        var starts = nodes.Where(n => n.Kind == ScriptNodeKind.Start).ToArray();
        if (starts.Length != 1) throw new InvalidDataException("Нужен ровно один блок «Начало».");
        if (nodes.Count == 1)
            throw new InvalidDataException("В сцене есть только блок «Начало». Другие блоки не найдены.");
        var map = nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            if (!(subsystem && node.Kind == ScriptNodeKind.End)) ValidateCommand(node);
            int portIndex = 0;
            foreach (var (_, target) in node.Outputs())
            {
                int outputIndex = portIndex++;
                if (node.Kind == ScriptNodeKind.Comment && target == null) continue;
                if (string.IsNullOrEmpty(target) || !map.ContainsKey(target))
                    Fail(node, "соедините все выходы с существующими блоками");
                if (map[target!].Kind == ScriptNodeKind.Start) Fail(node, "нельзя соединять выход с блоком «Начало»");
                if (map[target!].Kind is ScriptNodeKind.Comment or ScriptNodeKind.Initialization) Fail(node, "целевой блок не имеет портов");
                if (node.TargetInput(outputIndex) >= (map[target!].Plugin?.Inputs.Length ?? 1)) Fail(node, "целевой входной порт отсутствует");
            }
        }
        var connectedTriggers = nodes.SelectMany(node => node.Outputs()).Where(port => port.Target != null)
            .Select(port => port.Target!).ToHashSet(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var active = new HashSet<string>(StringComparer.Ordinal);
        void Visit(GraphNode node)
        {
            if (active.Contains(node.Id)) Fail(node, "произвольные циклы не поддерживаются; используйте блок While или For Each");
            if (!visited.Add(node.Id)) return;
            active.Add(node.Id);
            foreach (var (_, target) in node.Outputs())
                if (target != null) Visit(map[target]);
            active.Remove(node.Id);
        }
        Visit(starts[0]);
        foreach (var trigger in nodes.Where(node => node.IsTrigger)) Visit(trigger);
        bool anchorTransfers = nodes.Any(node => node.Kind == ScriptNodeKind.SendFlow);
        bool added;
        do
        {
            added = false;
            foreach (var send in nodes.Where(node => node.Kind == ScriptNodeKind.SendFlow && visited.Contains(node.Id)))
            {
                if (!map.TryGetValue(send.Target, out var anchor) || anchor.Kind != ScriptNodeKind.Anchor) Fail(send, "выберите существующий якорь этой сцены");
                if (!visited.Contains(send.Target)) { Visit(map[send.Target]); added = true; }
            }
        } while (added);
        if (nodes.Any(n => !visited.Contains(n.Id) && n.Kind is not (ScriptNodeKind.Comment or ScriptNodeKind.Initialization)))
            throw new InvalidDataException("Есть блоки, недостижимые из «Начала». Соедините или удалите их.");
        if (anchorTransfers) ValidateAnchorScopes(map, starts[0].Id, connectedTriggers);

        var code = new StringBuilder("-- Сгенерировано из блок-схемы KNE.\nfunction ").Append(graph.FunctionName).Append("()\n");
        code.Append(anchorTransfers ? "    local __kne_run, __kne_flow\n    __kne_run = function(__kne_node, __kne_stop)\n" : "    local __kne_run\n    __kne_run = function(__kne_node, __kne_stop)\n")
            .Append("        while __kne_node and __kne_node ~= __kne_stop do\n");
        var lines = new Dictionary<string, int>(nodes.Count, StringComparer.Ordinal);
        int line = 1;
        foreach (var chunk in code.GetChunks()) line += chunk.Span.Count('\n');
        bool first = true;
        foreach (var node in nodes.Where(n => n.Kind != ScriptNodeKind.Initialization).OrderBy(n => n.Id, StringComparer.Ordinal))
        {
            var id = Quote(node.Id);
            code.Append(first ? "            if " : "            elseif ").Append("__kne_node == ").Append(id).Append(" then\n");
            line++;
            first = false;
            void Line(string value)
            {
                code.Append("                ").Append(value).Append('\n');
                line += 1 + value.AsSpan().Count('\n');
            }

            // Old frame catalogs keep the last marker for an ID, including the
            // second marker inside While. Lines are one-based in the debugger.
            void Marker(string indent = "")
            {
                lines[node.Id] = line;
                Line($"{indent}if kne_runtime_node then kne_runtime_node({id}) end");
            }
            Marker();
            Line($"if kne_plugin_node then kne_plugin_node({Quote(node.Kind.ToString())}, {id}) end");
            if (editorPreview) Line($"kne_editor_node({id})");
            // Keep the generated line spans stable so subsystem failures use the same frame IDs.
            string command = subsystem && node.Kind == ScriptNodeKind.End ? "clear_shaders(false)" : Command(node);
            if (command.Length > 0) Line(command);
            if (editorPreview && node.Kind is ScriptNodeKind.Start or ScriptNodeKind.End or ScriptNodeKind.SetVariable or ScriptNodeKind.Condition or ScriptNodeKind.Comment or ScriptNodeKind.SetFlag)
                Line("kne_editor_pause()");
            switch (node.Kind)
            {
                case ScriptNodeKind.Plugin:
                    Line($"local output = kne_execute_plugin_block({Quote(node.Plugin!.BlockId)}, {Quote(node.Plugin.Parameters.ToJsonString())})");
                    Line($"__kne_node = ({{{string.Join(", ", node.Options.Select(o => Quote(o.Target!)))}}})[output]");
                    break;
                case ScriptNodeKind.SendFlow:
                    Line($"return {Quote(node.Target)}");
                    break;
                case ScriptNodeKind.RestartGame:
                case ScriptNodeKind.ExitGame:
                case ScriptNodeKind.MainMenu:
                    Line(SystemCallCompiler.Compile(node));
                    Line("return");
                    break;
                case var kind when TriggerData.Events.ContainsKey(kind):
                    Line($"kne_await_event({Quote(System.Text.Json.JsonSerializer.Serialize(node.Trigger, CommandJson))})");
                    Line($"__kne_node = {Quote(node.Next!)}");
                    break;
                case ScriptNodeKind.TextInput:
                    Line($"local answer = text_input({Quote(System.Text.Json.JsonSerializer.Serialize(node.Input ?? new TextInputSettings(), CommandJson))})");
                    Line($"if answer == 'error' then __kne_node = {(node.Input is { BranchOnResult: true, HasErrorOutput: true } ? Quote(node.True!) : Quote(node.Next!))} elseif answer == 'cancel' then __kne_node = {(node.Input is { BranchOnResult: true, HasCancelOutput: true } ? Quote(node.False!) : Quote(node.Next!))} else __kne_node = {Quote(node.Next!)} end");
                    break;
                case ScriptNodeKind.RandomBranch:
                    Line($"local answer = kne_random_branch({{{string.Join(", ", node.Options.Select(option => Number(option.Weight)))}}})");
                    Line($"__kne_node = ({{{string.Join(", ", node.Options.Select(option => Quote(option.Target!)))}}})[answer]");
                    break;
                case ScriptNodeKind.Choice:
                case ScriptNodeKind.TimedChoice:
                    if (node.Kind == ScriptNodeKind.Choice && node.ChoicePlacement == null && node.ChoiceTextAlignment == null && node.Options.All(o => o.Lock == null))
                        Line($"local answer = choice({Quote(node.Text)}, {{{string.Join(", ", node.Options.Select(o => Quote(o.Text)))}}})");
                    else
                    {
                        var request = new ChoiceRequest { Prompt = node.Text, Options = node.Options.Select(o => new ChoiceRequestOption(o.Text, o.Lock)).ToArray(),
                            Placement = node.ChoicePlacement, TextAlignment = node.ChoiceTextAlignment,
                            Timer = node.Kind == ScriptNodeKind.TimedChoice ? node.ChoiceSettings ?? new ChoiceSettings() : null };
                        Line($"local answer = kne_choice({Quote(System.Text.Json.JsonSerializer.Serialize(request, CommandJson))})");
                    }
                    Line($"__kne_node = ({{{string.Join(", ", node.Options.Select(o => Quote(o.Target!)))}}})[answer]");
                    break;
                case ScriptNodeKind.Condition:
                case ScriptNodeKind.Branching:
                case ScriptNodeKind.CompareVariables:
                case ScriptNodeKind.CompoundCondition:
                case ScriptNodeKind.CheckFlag:
                    Line($"if {Comparison(node)} then __kne_node = {Quote(node.True!)} else __kne_node = {Quote(node.False!)} end");
                    break;
                case ScriptNodeKind.Switch:
                    for (int i = 0; i < node.Options.Count; i++)
                    {
                        var option = node.Options[i];
                        Line($"{(i == 0 ? "if" : "elseif")} state[{Quote(node.Variable)}] == {CaseLiteral(node, option.Text)} then");
                        Line($"    {RunBody(option.Target!, node.Next!)}");
                    }
                    Line($"else {RunBody(node.False!, node.Next!)} end");
                    Line($"__kne_node = {Quote(node.Next!)}");
                    break;
                case ScriptNodeKind.While:
                    Line("local __kne_iterations = 0");
                    Line("while true do");
                    Marker("    ");
                    Line($"    if not ({Comparison(node)}) then break end");
                    Line("    __kne_iterations = __kne_iterations + 1");
                    Line("    if __kne_iterations > 10000 then error('Цикл While превысил 10000 итераций') end");
                    Line($"    {RunBody(node.True!, node.Next!)}");
                    Line("end");
                    Line($"__kne_node = {Quote(node.Next!)}");
                    break;
                case ScriptNodeKind.ForEach:
                    Line($"local __kne_collection = state[{Quote(node.Path)}]");
                    Line("if type(__kne_collection) ~= 'table' then error('For Each требует массив в state') end");
                    Line("local __kne_size = 0");
                    Line("for __kne_key in pairs(__kne_collection) do");
                    Line("    __kne_size = __kne_size + 1");
                    Line("    if __kne_size > 10000 or type(__kne_key) ~= 'number' or __kne_key % 1 ~= 0 or __kne_key < 1 or __kne_key > 10000 then error('For Each требует массив с индексами от 1 до 10000') end");
                    Line("end");
                    Line("for __kne_index = 1, __kne_size do if __kne_collection[__kne_index] == nil then error('For Each не допускает пропущенных индексов') end end");
                    Line("for __kne_index, __kne_value in ipairs(__kne_collection) do");
                    Line($"    state[{Quote(node.Variable)}] = __kne_value; state[{Quote(node.IterationKey)}] = __kne_index");
                    Line($"    {RunBody(node.True!, node.Next!)}");
                    Line("end");
                    Line($"__kne_node = {Quote(node.Next!)}");
                    break;
                case ScriptNodeKind.TryCatch:
                    Line($"local __kne_ok, __kne_error = pcall(function() {(anchorTransfers ? "return " : "")}__kne_run({Quote(node.True!)}, {Quote(node.Next!)}) end)");
                    if (anchorTransfers)
                        Line("if __kne_ok and __kne_error then return __kne_error end");
                    Line("if not __kne_ok then");
                    Line($"    state[{Quote(node.Variable)}] = tostring(__kne_error)");
                    Line($"    {RunBody(node.False!, node.Next!)}");
                    Line("end");
                    Line($"__kne_node = {Quote(node.Next!)}");
                    break;
                case ScriptNodeKind.Parallel:
                case ScriptNodeKind.Async:
                    string branches = string.Join(", ", node.Options.Select(o => anchorTransfers ? $"function() __kne_flow({Quote(o.Target!)}, {Quote(node.Next!)}) end" : $"function() __kne_run({Quote(o.Target!)}, {Quote(node.Next!)}) end"));
                    Line(node.Kind == ScriptNodeKind.Parallel ? $"kne_parallel({{{branches}}})" : $"state[{Quote(node.Variable)}] = kne_async({{{branches}}})");
                    Line($"__kne_node = {Quote(node.Next!)}");
                    break;
                default:
                    Line("__kne_node = " + (node.Kind is ScriptNodeKind.End or ScriptNodeKind.GotoScene || node.Next == null ? "nil" : Quote(node.Next)));
                    break;
            }
        }
        code.Append("            else\n                error('Неизвестный блок')\n            end\n        end\n    end\n");
        if (anchorTransfers) code.Append("    __kne_flow = function(entry, stop)\n        while entry do entry = __kne_run(entry, stop) end\n    end\n");
        foreach (var trigger in nodes.Where(node => node.IsTrigger && !connectedTriggers.Contains(node.Id)))
            code.Append("    kne_on_event(").Append(Quote(System.Text.Json.JsonSerializer.Serialize(trigger.Trigger, CommandJson)))
                .Append(anchorTransfers ? ", function() __kne_flow(" : ", function() __kne_run(").Append(Quote(trigger.Next!)).Append(", nil) end)\n");
        code.Append(anchorTransfers ? "    __kne_flow(" : "    __kne_run(").Append(Quote(starts[0].Id)).Append(", nil)\nend\n");
        return new ScriptCompilation(code.ToString(), lines.AsReadOnly());

        string RunBody(string entry, string stop) => anchorTransfers
            ? $"local __kne_jump = __kne_run({Quote(entry)}, {Quote(stop)}); if __kne_jump then return __kne_jump end"
            : $"__kne_run({Quote(entry)}, {Quote(stop)})";
    }
}
