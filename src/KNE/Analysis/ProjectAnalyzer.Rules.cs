// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text.Json;
using static KNE.ProjectDiagnosticSeverity;

namespace KNE;

public static partial class ProjectAnalyzer
{
    private static double? StaticNumber(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
        && double.IsFinite(value) ? value : null;

    private static bool IsDialogue(ScriptNodeKind kind) => kind is ScriptNodeKind.Dialogue or ScriptNodeKind.AutoDialogue or
        ScriptNodeKind.EffectDialogue or ScriptNodeKind.ReverseDialogue;

    private static bool HasCondition(ScriptNodeKind kind) => kind is ScriptNodeKind.Condition or ScriptNodeKind.Branching or ScriptNodeKind.CompareVariables
        or ScriptNodeKind.CompoundCondition or ScriptNodeKind.CheckFlag or ScriptNodeKind.While or ScriptNodeKind.ConditionalGoto or ScriptNodeKind.WaitCondition;

    private static bool OpaqueBlock(ScriptNodeKind kind) => kind is ScriptNodeKind.Plugin or ScriptNodeKind.Script or ScriptNodeKind.CallVisualLua
        or ScriptNodeKind.IncludeLua or ScriptNodeKind.IncludeCs or ScriptNodeKind.Subsystem or ScriptNodeKind.LuaBlock;

    private static bool UsesList(ScriptNodeKind kind) =>
        kind is >= ScriptNodeKind.DeleteList and <= ScriptNodeKind.ListRandom and not ScriptNodeKind.ListExists;

    private static bool IndexedListAccess(ScriptNodeKind kind) =>
        kind is ScriptNodeKind.ListGet or ScriptNodeKind.ListInsert or ScriptNodeKind.ListRemoveAt or ScriptNodeKind.ListSet;

    private static string? WrittenState(ScriptNode node)
    {
        return node.Kind switch
        {
            ScriptNodeKind.SetVariable or ScriptNodeKind.SetFlag or ScriptNodeKind.Random or ScriptNodeKind.CopyVariable or ScriptNodeKind.ResetVariable or
                ScriptNodeKind.TryCatch or ScriptNodeKind.ForEach or ScriptNodeKind.ListLength or ScriptNodeKind.ListGet or ScriptNodeKind.ListContains or
                ScriptNodeKind.ListIndexOf or ScriptNodeKind.ListIsEmpty or ScriptNodeKind.ListExists or ScriptNodeKind.ListRandom or
                >= ScriptNodeKind.StringConcat and <= ScriptNodeKind.ConvertType => node.Variable,
            ScriptNodeKind.TextInput => node.Input is { } input ? (string.IsNullOrWhiteSpace(input.StateArray) ? input.Variable : input.StateArray)
                : new TextInputSettings().Variable,
            _ when CalculationCompiler.IsCalculation(node.Kind) || SystemBlocks.All.GetValueOrDefault(node.Kind)?.Result == "state" => node.Variable,
            _ => null
        };
    }

    private static LogicOperand SystemArgument(ScriptNode node, string key) =>
        node.SystemArguments?.GetValueOrDefault(key) ?? SystemBlocks.DefaultOperand(key);

    private static void AnalyzeProjectRules(Dictionary<string, (VisualScript Graph, HashSet<string> Reachable)> graphs,
        List<Function> functions, List<Source> sources, Dictionary<string, (string Target, string Screen)> shaderLayers,
        VariableAnalysis variables, HashSet<string> assigned, List<ProjectDiagnostic> findings, CancellationToken token)
    {
        var lists = new HashSet<string>(StringComparer.Ordinal);
        var persistentReads = new HashSet<string>(StringComparer.Ordinal);
        var persistentWrites = new List<(string Key, string Path, int? Line, string? Block)>();
        var scriptCalls = new List<(Source Source, string Name, int Index, List<string?> Arguments)>();
        bool unknownLists = false, unknownPersistentReads = false;
        foreach (var (path, scene) in graphs)
        {
            token.ThrowIfCancellationRequested();
            foreach (var node in scene.Graph.Nodes)
            {
                if (WrittenState(node) is { } key) variables.Initialize(key);
                if (node.Kind == ScriptNodeKind.ForEach) variables.Initialize(node.IterationKey);
                if (node.Kind == ScriptNodeKind.CreateList) lists.Add((node.Logic ?? new()).List);
                if (node.Kind == ScriptNodeKind.ListCopy) lists.Add((node.Logic ?? new()).OtherList);
                if (node.Kind is ScriptNodeKind.IncludeCs or ScriptNodeKind.Plugin)
                {
                    variables.MarkDynamic();
                    unknownLists = unknownPersistentReads = true;
                }
                if (node.Kind is ScriptNodeKind.PersistentGet or ScriptNodeKind.PersistentHas or ScriptNodeKind.PersistentSet)
                {
                    var operand = SystemArgument(node, "key");
                    ObservePersistent(node.Kind == ScriptNodeKind.PersistentSet, operand.Kind == "string" ? operand.Value : null, path, null, node.Id);
                }
            }
        }
        foreach (var source in sources)
        {
            token.ThrowIfCancellationRequested();
            for (int i = 0; i + 1 < source.Tokens.Count; i++)
            {
                string name = source.Tokens[i].Text;
                if (name is "_G" or "_ENV" or "rawset" or "load" or "loadfile" or "dofile" or "include_cs")
                {
                    unknownLists = unknownPersistentReads = true;
                    variables.MarkDynamic();
                }
                if (!IsGlobalCall(source.Tokens, i) || !(name.StartsWith("list_", StringComparison.Ordinal) ||
                    name is "create_list" or "clear_list" or "delete_list" or "persistent_get" or "persistent_has" or "persistent_set" or "save_named")) continue;
                var args = LiteralArguments(source.Tokens, i + 1);
                scriptCalls.Add((source, name, i, args));
                if (name is "persistent_set" or "persistent_get" or "persistent_has")
                    ObservePersistent(name == "persistent_set", args.FirstOrDefault(), source.Path, source.Tokens[i].Line, null);
                if (name is "create_list" or "list_copy")
                {
                    if (args.ElementAtOrDefault(name == "create_list" ? 0 : 1) is { } list) lists.Add(list);
                    else unknownLists = true;
                }
            }
        }
        foreach (var (source, name, index, args) in scriptCalls)
        {
            int? line = ScriptDocument.IsVisualLuaPath(source.Path) ? null : source.Tokens[index].Line;
            if (name == "save_named" && (args.FirstOrDefault() is { } slot && string.IsNullOrWhiteSpace(slot) || args.Count == 0))
                findings.Add(new(Warning, "KNE323", source.Path, line, "Сохранение в слот без имени."));
            if (IsScriptListOperation(name) && !unknownLists)
                foreach (string list in args.Take(name == "list_merge" ? 2 : 1).OfType<string>())
                    if (!lists.Contains(list)) findings.Add(new(Error, "KNE210", source.Path, line, $"Не найден список «{list}»."));
        }
        if (!unknownPersistentReads)
            foreach (var write in persistentWrites)
                if (!persistentReads.Contains(write.Key))
                    findings.Add(new(Warning, "KNE322", write.Path, write.Line,
                        $"Persistent-переменная «{write.Key}» изменяется, но нигде явно не читается.", write.Block));

        foreach (var (path, scene) in graphs)
        {
            token.ThrowIfCancellationRequested();
            var analysis = new GraphRules(path, scene.Graph, shaderLayers, variables, unknownLists ? null : lists, findings, token);
            analysis.Run();
        }
        AnalyzeNavigationRules(graphs, functions, assigned, findings, token);
        foreach (var source in sources)
        {
            token.ThrowIfCancellationRequested();
            AnalyzeScriptConditions(source, variables, findings);
        }

        void ObservePersistent(bool write, string? key, string path, int? line, string? block)
        {
            if (key == null) { if (!write) unknownPersistentReads = true; return; }
            if (write) persistentWrites.Add((key, path, line, block));
            else persistentReads.Add(key);
        }
    }

    private static bool IsScriptListOperation(string name) =>
        name is "delete_list" or "clear_list" or "list_length" or "list_is_empty" or "list_get" or "list_set" or "list_add"
            or "list_insert" or "list_remove_at" or "list_index_of" or "list_contains" or "list_remove" or "list_merge"
            or "list_copy" or "list_shuffle" or "list_sort" or "list_random";

    private sealed partial class GraphRules(string path, VisualScript graph, Dictionary<string, (string Target, string Screen)> shaderLayers,
        VariableAnalysis variables, HashSet<string>? lists, List<ProjectDiagnostic> findings, CancellationToken token)
    {
        private readonly Dictionary<string, ScriptNode> nodes = graph.Nodes.ToDictionary(node => node.Id, StringComparer.Ordinal);
        private readonly Dictionary<string, object?> defaults = variables.ConstantDefaults();

        private void Add(ProjectDiagnosticSeverity severity, string code, string message, ScriptNode? node = null) =>
            findings.Add(new(severity, code, path, null, message, node?.Id));

        private IEnumerable<string> Successors(ScriptNode node)
        {
            if (node.Kind == ScriptNodeKind.SendFlow)
            {
                if (nodes.TryGetValue(node.Target, out var anchor) && anchor.Kind == ScriptNodeKind.Anchor) yield return anchor.Id;
                yield break;
            }
            foreach (var (_, target) in node.Outputs())
                if (target != null && nodes.ContainsKey(target)) yield return target;
        }

        internal void Run()
        {
            if (graph.Nodes.Count(node => node.Kind != ScriptNodeKind.Comment && !ShaderLibrary.IsData(node)) > 50 &&
                graph.Nodes.All(node => node.Kind != ScriptNodeKind.Subsystem))
                Add(Information, "KNE702", "Сцена длиннее 50 блоков и не разбита на подсистемы.");

            AnalyzeMusicTransfers();
            var incoming = graph.Nodes.SelectMany(Successors).ToLookup(id => id, StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            // Facts live only inside a single-entry, straight-line segment. Starting
            // branches with empty facts keeps findings independent of route order.
            foreach (var node in graph.Nodes.Where(node => incoming[node.Id].Count() != 1)
                .Concat(graph.Nodes.Where(node => node.Outputs().Skip(1).Any()).SelectMany(Successors).Select(id => nodes[id]))
                .Concat(graph.Nodes))
            {
                if (visited.Contains(node.Id)) continue;
                AnalyzeSegment(node, incoming, visited);
            }
        }

        private void AnalyzeSegment(ScriptNode first, ILookup<string, string> incoming, HashSet<string> visited)
        {
            var facts = new Dictionary<string, object?>(defaults, StringComparer.Ordinal);
            var lengths = new Dictionary<string, int>(StringComparer.Ordinal);
            var activeShaders = new Dictionary<string, (string Target, string Screen)>(StringComparer.OrdinalIgnoreCase);
            for (ScriptNode? node = first; node != null && visited.Add(node.Id);)
            {
                token.ThrowIfCancellationRequested();
                AnalyzeNarrative(node, facts);
                AnalyzeLogic(node, facts, lengths);
                AnalyzeShaders(node, activeShaders);
                var targets = Successors(node).Distinct(StringComparer.Ordinal).ToArray();
                node = targets.Length == 1 && incoming[targets[0]].Count() == 1 ? nodes[targets[0]] : null;
            }
        }

        private void AnalyzeNarrative(ScriptNode node, Dictionary<string, object?> facts)
        {
            if (node.Kind == ScriptNodeKind.SendFlow && (!nodes.TryGetValue(node.Target, out var target) || target.Kind != ScriptNodeKind.Anchor))
                Add(Error, "KNE205", "Блок «Отправить поток» ссылается на несуществующий якорь.", node);
            if (node.Kind == ScriptNodeKind.RandomBranch && node.Options.Count == 1)
                Add(Warning, "KNE315", "У случайной ветки только один вариант.", node);
            if (node.Kind is ScriptNodeKind.Choice or ScriptNodeKind.TimedChoice)
            {
                foreach (string key in node.Options.SelectMany(option => option.Lock is { } condition
                    ? new[] { condition.Variable, condition.CompareVariable } : []).Where(key => key.Length > 0).Distinct(StringComparer.Ordinal))
                    variables.ReadCondition(key, path, null, node.Id, findings);
                if (node.Options.Count > 0 && node.Options.All(option => option.Lock is { } condition &&
                    facts.TryGetValue(condition.Variable, out var left) &&
                    (condition.CompareVariable.Length == 0 ? TypedLiteral(condition.ValueType, condition.Value) : facts.GetValueOrDefault(condition.CompareVariable, Unknown)) is var right &&
                    Compare(left, right, condition.Operator) == true))
                    Add(Warning, "KNE311", "Все варианты выбора заблокированы на этом пути.", node);
            }
            if (node.Kind == ScriptNodeKind.Title && !CanWaitAfter(node))
                Add(Warning, "KNE313", "После титра не найдено паузы или реплики.", node);
            if (node.Kind == ScriptNodeKind.TextInput)
            {
                var input = node.Input ?? new TextInputSettings();
                if (string.IsNullOrEmpty(input.InputMask) && input.ValidationMode == TextInputValidationMode.None)
                    Add(Warning, "KNE314", "Ввод текста без маски и без проверки.", node);
                if (string.IsNullOrWhiteSpace(input.Placeholder))
                    Add(Information, "KNE707", "Ввод текста без заполнителя.", node);
            }
            if (node.Kind == ScriptNodeKind.SaveNamed && SystemArgument(node, "slot") is { Kind: "string", Value: var slot } && string.IsNullOrWhiteSpace(slot))
                Add(Warning, "KNE323", "Сохранение в слот без имени.", node);
        }

        private bool CanWaitAfter(ScriptNode title)
        {
            var pending = new Stack<string>(Successors(title));
            var checkedNodes = new HashSet<string>(StringComparer.Ordinal);
            while (pending.TryPop(out string? id))
            {
                token.ThrowIfCancellationRequested();
                if (!checkedNodes.Add(id)) continue;
                var node = nodes[id];
                if (IsDialogue(node.Kind) || OpaqueBlock(node.Kind) ||
                    node.Kind is ScriptNodeKind.Pause or ScriptNodeKind.TextPause or ScriptNodeKind.Timer or ScriptNodeKind.Choice or ScriptNodeKind.TimedChoice
                    or ScriptNodeKind.TextInput or ScriptNodeKind.CallScene or ScriptNodeKind.GotoScene or ScriptNodeKind.ConditionalGoto) return true;
                foreach (string successor in Successors(node)) pending.Push(successor);
            }
            return false;
        }

        private void AnalyzeMusicTransfers()
        {
            foreach (var channel in graph.Nodes.Where(node => node.Kind == ScriptNodeKind.Music && node.Path.Length > 0).GroupBy(node => node.Channel))
            {
                var pending = new Queue<string>(channel.SelectMany(Successors));
                var visited = new HashSet<string>(StringComparer.Ordinal);
                while (pending.TryDequeue(out var id))
                {
                    token.ThrowIfCancellationRequested();
                    if (!visited.Add(id)) continue;
                    var node = nodes[id];
                    if (OpaqueBlock(node.Kind) || node.Kind == ScriptNodeKind.StopMusic && channel.Key == "music" ||
                        node.Kind == ScriptNodeKind.StopSound && node.Channel == channel.Key) continue;
                    if (node.Kind is ScriptNodeKind.GotoScene or ScriptNodeKind.ConditionalGoto or ScriptNodeKind.CallScene)
                        Add(Warning, "KNE319", $"Перед переходом на одном из путей не остановлена музыка на канале «{channel.Key}».", node);
                    if (node.Kind == ScriptNodeKind.CallScene) continue;
                    foreach (string next in Successors(node)) pending.Enqueue(next);
                }
            }
        }

        private void AnalyzeShaders(ScriptNode node, Dictionary<string, (string Target, string Screen)> active)
        {
            if (OpaqueBlock(node.Kind) || node.Kind is ScriptNodeKind.CallScene or ScriptNodeKind.ConditionalGoto)
                active.Clear();
            if (node.Kind == ScriptNodeKind.RemoveAllShaders) active.Clear();
            if (node.Kind == ScriptNodeKind.RemoveLayerShaders)
                foreach (string shader in active.Where(effect => effect.Value.Target == node.Target &&
                    (effect.Value.Target != "screen" || effect.Value.Screen == node.Path)).Select(effect => effect.Key).ToArray())
                    active.Remove(shader);
            if (node.Kind != ScriptNodeKind.ShaderContainer) return;
            string key = NormalizeReferencePath(node.Path);
            if (node.Shader?.Enabled == false) { active.Remove(key); return; }
            if (!shaderLayers.TryGetValue(key, out var layer)) return;
            if (active.Any(effect => !effect.Key.Equals(key, StringComparison.OrdinalIgnoreCase) && effect.Value == layer))
                Add(Warning, "KNE320", $"На слое «{layer.Target}» одновременно активны несколько шейдеров.", node);
            active[key] = layer;
            if (!LayerChangesAfter(node, layer.Target))
                Add(Information, "KNE705", $"В этой сцене шейдер применяется к неизменяемому слою «{layer.Target}».", node);
        }

        private bool LayerChangesAfter(ScriptNode application, string layer)
        {
            // A movement started before the shader may still be playing when it is applied.
            if (graph.Nodes.Any(node => node.Kind is ScriptNodeKind.MoveBackground or ScriptNodeKind.MoveCharacter or ScriptNodeKind.Animation &&
                MayChangeLayer(node, layer))) return true;
            var pending = new Stack<string>(Successors(application));
            var visited = new HashSet<string>(StringComparer.Ordinal);
            while (pending.TryPop(out var id))
            {
                token.ThrowIfCancellationRequested();
                if (!visited.Add(id)) continue;
                var node = nodes[id];
                if (MayChangeLayer(node, layer)) return true;
                if (node.Kind == ScriptNodeKind.RemoveAllShaders || node.Kind == ScriptNodeKind.RemoveLayerShaders && node.Target == layer) continue;
                foreach (string next in Successors(node)) pending.Push(next);
            }
            return false;
        }

        private static bool MayChangeLayer(ScriptNode node, string layer)
        {
            if (OpaqueBlock(node.Kind) || node.Kind is ScriptNodeKind.CallScene or ScriptNodeKind.GotoScene or ScriptNodeKind.ConditionalGoto or ScriptNodeKind.ShowVideo)
                return true;
            return layer switch
            {
                "background" => node.Kind is ScriptNodeKind.Background or ScriptNodeKind.HideBackground or ScriptNodeKind.MoveBackground or ScriptNodeKind.ClearBackgrounds
                    || node.Kind == ScriptNodeKind.Animation && node.Target == layer,
                "sprite" => node.Kind is ScriptNodeKind.Character or ScriptNodeKind.HideCharacter or ScriptNodeKind.MoveCharacter or ScriptNodeKind.ClearSprites
                    || node.Kind == ScriptNodeKind.Animation && node.Target == layer,
                "dialogue" => IsDialogue(node.Kind) || node.Kind is ScriptNodeKind.Choice or ScriptNodeKind.TimedChoice or ScriptNodeKind.TextInput
                    or ScriptNodeKind.ClearText or ScriptNodeKind.ConfigureDialogue,
                "screen" => node.Kind is ScriptNodeKind.ShowScreen or ScriptNodeKind.ConfigureButton,
                _ => IsDialogue(node.Kind) || node.Kind is ScriptNodeKind.Background or ScriptNodeKind.HideBackground or ScriptNodeKind.MoveBackground
                    or ScriptNodeKind.ClearBackgrounds or ScriptNodeKind.Character or ScriptNodeKind.HideCharacter or ScriptNodeKind.MoveCharacter
                    or ScriptNodeKind.ClearSprites or ScriptNodeKind.Animation or ScriptNodeKind.Flash or ScriptNodeKind.Shake or ScriptNodeKind.Camera
                    or ScriptNodeKind.ShowScreen or ScriptNodeKind.ConfigureButton or ScriptNodeKind.ConfigureDialogue or ScriptNodeKind.Choice
                    or ScriptNodeKind.TimedChoice or ScriptNodeKind.TextInput or ScriptNodeKind.ClearText or ScriptNodeKind.Title
            };
        }
    }
}
