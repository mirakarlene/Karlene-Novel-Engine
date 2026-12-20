// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using static KNE.Analysis.AnalysisSeverity;
using static KNE.LuaAnalysisSyntax;

namespace KNE.Analysis;

public static partial class AnalysisRules
{
    private sealed record SceneEdge(string Destination, bool PushesFrame, int? Line, string? Block, string? Command = null, bool Identifier = false);

    private static void AnalyzeNavigationRules(List<Function> functions, HashSet<string> assigned, List<AnalysisFinding> findings, CancellationToken token)
    {
        var unique = functions.GroupBy(f => f.Name, StringComparer.Ordinal).Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single(), StringComparer.Ordinal);
        var calls = new List<(string Source, SceneEdge Edge)>();
        var jumps = new List<(string Source, SceneEdge Edge)>();
        foreach (var function in unique.Values)
        {
            token.ThrowIfCancellationRequested();
            foreach (var edge in function.Transfers)
            {
                // A later file can shadow the transfer or its argument. As with
                // an opaque call, the remaining straight-line path is then unknown.
                if (edge.Command != null && (assigned.Contains(edge.Command) || edge.Identifier && assigned.Contains(edge.Destination))) break;
                if (!edge.PushesFrame && edge.Destination == function.Name)
                    findings.Add(new(Error, "KNE104", function.Path, edge.Line, $"Безусловный переход в ту же сцену {function.Name}() образует цикл без выхода.", edge.Block));
                if (unique.ContainsKey(edge.Destination)) (edge.PushesFrame ? calls : jumps).Add((function.Name, edge));
            }
        }

        // Walk backwards from one occupied frame. Each pass adds a pending call;
        // tail jumps only propagate that depth. This handles recursion and long
        // chains without recursively walking every route or counting jumps as calls.
        var incomingJumps = jumps.ToLookup(jump => jump.Edge.Destination, StringComparer.Ordinal);
        var deep = unique.ToDictionary(pair => pair.Key, _ => (SceneEdge?)null, StringComparer.Ordinal);
        for (int pushes = 0; pushes < 64 && deep.Count > 0; pushes++)
        {
            token.ThrowIfCancellationRequested();
            var next = new Dictionary<string, SceneEdge?>(StringComparer.Ordinal);
            foreach (var call in calls)
                if (deep.ContainsKey(call.Edge.Destination)) next.TryAdd(call.Source, call.Edge);
            var pending = new Queue<string>(next.Keys);
            while (pending.TryDequeue(out var target))
            {
                foreach (var jump in incomingJumps[target])
                    if (next.TryAdd(jump.Source, jump.Edge)) pending.Enqueue(jump.Source);
            }
            deep = next;
        }
        foreach (var (start, site) in deep)
            findings.Add(new(Error, "KNE206", unique[start].Path, site!.Line,
                $"Глубина вызовов сцен из {start}() превышает лимит 64.", site.Block));
    }

    private static IEnumerable<SceneEdge> GraphTransfers(GraphDocumentData graph)
    {
        var map = graph.GetNodes().ToDictionary(node => node.Id, StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        for (var node = graph.GetNodes().FirstOrDefault(node => node.Kind == ScriptNodeKind.Start);
             node != null && visited.Add(node.Id);)
        {
            if (node.Kind is ScriptNodeKind.GotoScene or ScriptNodeKind.CallScene)
                yield return new(node.Path, node.Kind == ScriptNodeKind.CallScene, null, node.Id);
            if (OpaqueBlock(node.Kind) || node.Kind is ScriptNodeKind.ConditionalGoto or ScriptNodeKind.Choice or ScriptNodeKind.TimedChoice
                or ScriptNodeKind.Parallel or ScriptNodeKind.Async || node.IsTrigger) break;
            var targets = node.Outputs().Select(port => port.Target).Distinct().Take(2).ToArray();
            string? next = node.Kind == ScriptNodeKind.SendFlow ? node.Target : targets.Length == 1 ? targets[0] : null;
            node = next is { } id ? map.GetValueOrDefault(id) : null;
        }
    }

    private static IEnumerable<SceneEdge> ScriptTransfers(IReadOnlyList<Lexeme> body)
    {
        for (int i = 0; i + 1 < body.Count; i++)
        {
            string name = body[i].Text;
            // Stop at a guard, a local jump or an opaque invocation. A transfer
            // inside a conditional is insufficient to prove overflow.
            if (name is "if" or "function" or "return" or "while" or "repeat" or "do" or "for" or "break" or "goto") break;
            if (!IsGlobalCall(body, i)) continue;
            if (name is "call" or "call_scene" or "goto_scene" or "jump")
            {
                if (i + 3 >= body.Count || body[i + 3].Text is not (")" or ",")) yield break;
                var argument = body[i + 2];
                string? literal = Literal(argument);
                string? destination = literal ?? (LuaSource.IsIdentifier(argument.Text) ? argument.Text : null);
                if (destination == null) yield break;
                bool call = name is "call" or "call_scene";
                yield return new(destination, call, body[i].Line, null, name, literal == null);
                if (!call) yield break;
            }
            else if (name is not ("d" or "kne_say" or "text_pause" or "print" or "console_write" or "background" or "show_character" or "play_music" or "stop_music"))
                yield break;
            if (body[i + 1].Token.Partner is int closing)
                while (i + 1 < body.Count && body[i + 1].Token.Start <= closing) i++;
        }
    }

    private static void AnalyzeScriptConditions(Source source, List<(string Key, string Path, int? Line)> conditions, List<AnalysisFinding> findings)
    {
        var tokens = source.Tokens;
        int? Line(int i) => ScriptPaths.IsVisualLuaPath(source.Path) ? null : tokens[i].Line;
        var labels = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < tokens.Count; i++)
        {
            string command = tokens[i].Text;
            if (command is "end" or "else" or "elseif" or "then" or "do" or "repeat" or "function" or "return" or "until" or "break") labels.Clear();
            if (command == "::" && i + 2 < tokens.Count && tokens[i + 2].Text == "::")
            {
                labels[tokens[i + 1].Text] = i;
                i += 2;
                continue;
            }
            if (command == "goto" && !IsGlobalCall(tokens, i) && i + 1 < tokens.Count && labels.ContainsKey(tokens[i + 1].Text))
            {
                findings.Add(new(Error, "KNE104", source.Path, Line(i), "Безусловный goto возвращается к тому же якорю без выхода."));
                labels.Clear();
            }
            if (command is not ("if" or "elseif" or "while")) continue;
            int end = i + 1;
            while (end < tokens.Count && tokens[end].Text is not ("then" or "do" or "end" or "function" or "while" or "if" or "elseif" or "return")) end++;
            if (end == tokens.Count || tokens[end].Text is not ("then" or "do")) continue;
            var keys = new HashSet<string>(StringComparer.Ordinal);
            for (int j = i + 1; j < end; j++)
                if (StateKey(tokens, j) is { } key) keys.Add(key);
            foreach (string key in keys) conditions.Add((key, source.Path, Line(i)));

            bool? constant = (end - i) switch
            {
                2 when tokens[i + 1].Text is "true" or "false" or "nil" => tokens[i + 1].Text == "true",
                4 => Compare(ScriptValue(tokens[i + 1]), ScriptValue(tokens[i + 3]), tokens[i + 2].Text),
                _ => null
            };
            if (constant is bool value)
                findings.Add(new(Warning, "KNE317", source.Path, Line(i), value ? "Условие всегда истинно." : "Условие всегда ложно."));
            if (command != "while" || constant == false || keys.Count == 0) continue;
            int bodyEnd = BlockEnd(tokens, end + 1);
            if (bodyEnd < 0) continue;
            var body = tokens.GetRange(end + 1, bodyEnd - end - 1);
            bool change = body.Select((item, index) => (item, index)).Any(p =>
                p.item.Text is "break" or "return" or "goto" ||
                IsGlobalCall(body, p.index) && p.item.Text is not ("d" or "kne_say" or "text_pause" or "print" or "console_write") ||
                StateKey(body, p.index) is { } key && keys.Contains(key) && body.Skip(p.index + 1).Take(4).Any(t => t.Text == "="));
            if (!change) findings.Add(new(Warning, "KNE318", source.Path, Line(i), "Тело While не изменяет переменные условия. Возможен бесконечный цикл."));
        }
    }

    private static string? StateKey(IReadOnlyList<Lexeme> tokens, int i)
    {
        if (tokens[i].Text != "state" || i > 0 && tokens[i - 1].Text is "." or ":" || i + 2 >= tokens.Count) return null;
        if (tokens[i + 1].Text == "." && LuaSource.IsIdentifier(tokens[i + 2].Text)) return tokens[i + 2].Text;
        return i + 3 < tokens.Count && tokens[i + 1].Text == "[" && tokens[i + 3].Text == "]" ? Literal(tokens[i + 2]) : null;
    }

    private static object? ScriptValue(Lexeme token)
    {
        if (Literal(token) is { } text) return text;
        if (StaticNumber(token.Text) is double value) return value;
        return token.Text switch { "true" => true, "false" => false, "nil" => null, _ => Unknown };
    }
}
