// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;
using System.Text.Json;
using static KNE.ProjectDiagnosticSeverity;
using static KNE.LuaAnalysisSyntax;

namespace KNE;

public static partial class ProjectAnalyzer
{
    private static readonly object Unknown = new();

    private static object? TypedLiteral(string kind, string value) => kind switch
    {
        "number" when StaticNumber(value) is double number => number,
        "boolean" when bool.TryParse(value, out bool flag) => flag,
        "string" => value,
        "nil" or "null" => null,
        _ => Unknown
    };

    private static string Operator(ScriptComparison comparison) => comparison switch
    {
        ScriptComparison.Equal => "==", ScriptComparison.NotEqual => "~=",
        ScriptComparison.Greater => ">", ScriptComparison.Less => "<",
        ScriptComparison.GreaterOrEqual => ">=", _ => "<="
    };

    private static bool? Compare(object? left, object? right, ScriptComparison comparison) => Compare(left, right, Operator(comparison));

    private static bool? Compare(object? left, object? right, string comparison)
    {
        if (ReferenceEquals(left, Unknown) || ReferenceEquals(right, Unknown)) return null;
        if (comparison == "==") return Equals(left, right);
        if (comparison is "~=" or "!=") return !Equals(left, right);
        int? order = (left, right) switch
        {
            (double a, double b) => a.CompareTo(b),
            (string a, string b) => Encoding.UTF8.GetBytes(a).AsSpan().SequenceCompareTo(Encoding.UTF8.GetBytes(b)),
            _ => null
        };
        return comparison switch
        {
            ">" => order is null ? null : order > 0, "<" => order is null ? null : order < 0,
            ">=" => order is null ? null : order >= 0, "<=" => order is null ? null : order <= 0, _ => null
        };
    }

    private sealed partial class GraphRules
    {
        private void AnalyzeLogic(ScriptNode node, Dictionary<string, object?> facts, Dictionary<string, int> lengths)
        {
            if (HasCondition(node.Kind) || node.Kind == ScriptNodeKind.Switch)
            {
                var operands = ConditionVariables(node, out int depth);
                foreach (string key in operands) variables.ReadCondition(key, path, null, node.Id, findings);
                bool? constant = node.Kind == ScriptNodeKind.Switch ? null : EvaluateCondition(node, facts);
                if (constant is bool value)
                    Add(Warning, "KNE317", value ? "Условие всегда истинно на этом пути." : "Условие всегда ложно на этом пути.", node);
                if (depth > 10) Add(Warning, "KNE326", "Условие вложено глубже 10 уровней.", node);
                if (node.Kind == ScriptNodeKind.While && constant != false && operands.Count > 0 && !LoopCanChange(node, operands))
                    Add(Warning, "KNE318", "Тело While не изменяет переменные условия. Возможен бесконечный цикл.", node);
            }

            var logic = node.Logic ?? new LogicSettings();
            if (UsesList(node.Kind) || node.Kind == ScriptNodeKind.Random && !string.IsNullOrWhiteSpace(node.Logic?.List))
            {
                CheckList(logic.List);
                if (node.Kind == ScriptNodeKind.ListMerge) CheckList(logic.OtherList);
                if (IndexedListAccess(node.Kind))
                {
                    var index = Operand(logic.Index, facts);
                    if (index is double number)
                    {
                        if (number < 0 || Math.Truncate(number) != number ||
                            lengths.TryGetValue(logic.List, out int length) && number >= length + (node.Kind == ScriptNodeKind.ListInsert ? 1 : 0))
                            Add(Error, "KNE209", "Индекс массива вне диапазона. Индексы начинаются с 0.", node);
                    }
                    else if (!ReferenceEquals(index, Unknown))
                        Add(Error, "KNE211", "Индекс массива должен быть числом.", node);
                }
            }
            switch (node.Kind)
            {
                case ScriptNodeKind.CreateList:
                    using (var json = JsonDocument.Parse(logic.InitialValues.Length == 0 ? "[]" : logic.InitialValues))
                        if (json.RootElement.ValueKind == JsonValueKind.Array) lengths[logic.List] = json.RootElement.GetArrayLength();
                    break;
                case ScriptNodeKind.ClearList: lengths[logic.List] = 0; break;
                case ScriptNodeKind.DeleteList: lengths[logic.List] = -1; break;
                case ScriptNodeKind.ListAdd:
                case ScriptNodeKind.ListInsert:
                case ScriptNodeKind.ListRemoveAt:
                    if (lengths.TryGetValue(logic.List, out int size) && size >= 0 && (size > 0 || node.Kind != ScriptNodeKind.ListRemoveAt))
                        lengths[logic.List] = size + (node.Kind == ScriptNodeKind.ListRemoveAt ? -1 : 1);
                    break;
                case ScriptNodeKind.ListRemove: lengths.Remove(logic.List); break;
                case ScriptNodeKind.ListMerge:
                    if (lengths.TryGetValue(logic.List, out int target) && lengths.TryGetValue(logic.OtherList, out int source) && target >= 0 && source >= 0)
                        lengths[logic.List] = target + source;
                    else lengths.Remove(logic.List);
                    break;
                case ScriptNodeKind.ListCopy:
                    if (lengths.TryGetValue(logic.List, out int count) && count >= 0) lengths[logic.OtherList] = count;
                    else lengths.Remove(logic.OtherList);
                    break;
            }

            if (WrittenState(node) is { } destination)
            {
                var result = node.Kind switch
                {
                    ScriptNodeKind.SetVariable => TypedLiteral(node.ValueKind.ToString().ToLowerInvariant(), node.Value),
                    ScriptNodeKind.SetFlag => TypedLiteral("boolean", node.Value),
                    ScriptNodeKind.CopyVariable => Operand(logic.A, facts),
                    _ when CalculationCompiler.IsCalculation(node.Kind) => AnalyzeCalculation(node, facts),
                    _ => Unknown
                };
                facts[destination] = result;
                if (node.Kind == ScriptNodeKind.ForEach) facts[node.IterationKey] = Unknown;
            }
            if (OpaqueBlock(node.Kind) || node.Kind is ScriptNodeKind.CallScene or ScriptNodeKind.ConditionalGoto or ScriptNodeKind.SendFlow or ScriptNodeKind.Anchor)
            {
                facts.Clear();
                lengths.Clear();
            }

            void CheckList(string name)
            {
                if (lengths.GetValueOrDefault(name) < 0 || lists != null && !lists.Contains(name))
                    Add(Error, "KNE210", $"Не найден список «{name}».", node);
            }
        }

        private static HashSet<string> ConditionVariables(ScriptNode node, out int depth)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            depth = 1;
            if (node.Kind != ScriptNodeKind.CompoundCondition)
            {
                names.Add(node.Variable);
                if (node.Kind == ScriptNodeKind.CompareVariables) names.Add(node.CompareVariable);
                return names;
            }
            var pending = new Stack<(LogicCondition Condition, int Depth)>();
            pending.Push(((node.Logic ?? new()).Condition, 1));
            while (pending.TryPop(out var item))
            {
                depth = Math.Max(depth, item.Depth);
                if (item.Condition.Operator == "compare")
                {
                    if (item.Condition.A.Kind == "variable") names.Add(item.Condition.A.Value);
                    if (item.Condition.B.Kind == "variable") names.Add(item.Condition.B.Value);
                }
                foreach (var child in item.Condition.Children) pending.Push((child, item.Depth + 1));
            }
            return names;
        }

        private static object? Operand(LogicOperand operand, Dictionary<string, object?> facts) =>
            operand.Kind == "variable" ? facts.GetValueOrDefault(operand.Value, Unknown) : TypedLiteral(operand.Kind, operand.Value);

        private static bool? EvaluateCondition(ScriptNode node, Dictionary<string, object?> facts)
        {
            if (node.Kind == ScriptNodeKind.CompoundCondition) return Evaluate((node.Logic ?? new()).Condition);
            return Compare(facts.GetValueOrDefault(node.Variable, Unknown),
                node.Kind == ScriptNodeKind.CompareVariables ? facts.GetValueOrDefault(node.CompareVariable, Unknown)
                    : TypedLiteral(node.Kind == ScriptNodeKind.CheckFlag ? "boolean" : node.ValueKind.ToString().ToLowerInvariant(), node.Value),
                node.Comparison);

            bool? Evaluate(LogicCondition condition)
            {
                if (condition.Operator == "compare") return Compare(Operand(condition.A, facts), Operand(condition.B, facts), condition.Comparison);
                if (condition.Operator == "not") return !Evaluate(condition.Children[0]);
                bool and = condition.Operator == "and";
                foreach (var child in condition.Children)
                {
                    // Lua short-circuits. Unknown earlier operands can fail before later constants are reached.
                    bool? value = Evaluate(child);
                    if (value == null || value != and) return value;
                }
                return and;
            }
        }

        private bool LoopCanChange(ScriptNode loop, HashSet<string> keys)
        {
            if (loop.True == null || !nodes.ContainsKey(loop.True)) return true;
            var pending = new Stack<string>();
            pending.Push(loop.True);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            while (pending.TryPop(out var id))
            {
                token.ThrowIfCancellationRequested();
                if (id == loop.Next || !visited.Add(id)) continue;
                var node = nodes[id];
                if (OpaqueBlock(node.Kind) || node.Kind is ScriptNodeKind.CallScene or ScriptNodeKind.GotoScene or ScriptNodeKind.ConditionalGoto
                    or ScriptNodeKind.SendFlow or ScriptNodeKind.End || SystemBlocks.EndsSession(node.Kind)
                    || node.Kind == ScriptNodeKind.ForEach && keys.Contains(node.IterationKey)
                    || WrittenState(node) is { } key && keys.Contains(key)) return true;
                foreach (string next in Successors(node)) pending.Push(next);
            }
            return false;
        }

        private object? AnalyzeCalculation(ScriptNode node, Dictionary<string, object?> facts)
        {
            // Interpret just the bounded compiler's vocabulary. This shares its precedence,
            // formula locals and operand selection without opening a Lua state or running scripts.
            var code = Lex(CalculationCompiler.Compile(node.Kind, node.Calculation ?? new CalculationSettings(), node.Variable));
            var locals = new Dictionary<string, object?>(StringComparer.Ordinal);
            var errors = new HashSet<string>(StringComparer.Ordinal);
            object? result = Unknown;
            int position = 0;
            while (position < code.Count)
            {
                if (code[position].Text == "local" && position + 3 < code.Count)
                {
                    string name = code[position + 1].Text;
                    position += 3;
                    locals[name] = Read();
                }
                else if (code[position].Text == "=")
                {
                    position++;
                    result = Read();
                }
                else position++;
            }
            return result;

            object? Read()
            {
                var current = code[position++];
                if (StaticNumber(current.Text) is double number) return number;
                if (Literal(current) is { } text) return text;
                if (locals.TryGetValue(current.Text, out var local)) return local;
                if (current.Text == "state")
                {
                    var key = Literal(code[position + 1])!;
                    position += 3;
                    return facts.GetValueOrDefault(key, Unknown);
                }
                if (current.Text == "{")
                {
                    // Walk weighted rows for invalid operands, but never predict the random result.
                    ReadArguments("}");
                    return Unknown;
                }
                if (!current.Text.StartsWith("kne_", StringComparison.Ordinal)) return Unknown;
                position++;
                var arguments = ReadArguments(")");
                if (current.Text == "kne_math_value")
                {
                    if (arguments[0] is not double && !ReferenceEquals(arguments[0], Unknown))
                        Report("KNE211", $"В вычислении требуется число. Проверьте переменную «{arguments[1]}».");
                    return arguments[0] is double ? arguments[0] : Unknown;
                }
                if (current.Text == "kne_math_constant") return arguments[0] switch
                {
                    "pi" => Math.PI, "tau" => Math.Tau, "e" => Math.E, "phi" => (1 + Math.Sqrt(5)) / 2,
                    "half_pi" => Math.PI / 2, "sqrt2" => Math.Sqrt(2), _ => Unknown
                };
                if (current.Text != "kne_math_op") return Unknown;
                string op = (string)arguments[0]!;
                if (op is "div" or "mod" && arguments[2] is 0d ||
                    op == "remap" && arguments[2] is double low && arguments[3] is double high && low == high)
                    Report("KNE208", "Деление на ноль в блоке вычислений.");
                if (arguments.Skip(1).Any(argument => argument is not double)) return Unknown;
                double a = (double)arguments[1]!, b = arguments.Count > 2 ? (double)arguments[2]! : 0;
                double value = op switch
                {
                    "add" => a + b, "sub" => a - b, "mul" => a * b, "div" => a / b,
                    "mod" => b == 0 ? double.NaN : a - Math.Floor(a / b) * b, "pow" => Math.Pow(a, b), "sqrt" => Math.Sqrt(a),
                    "sin" => Math.Sin(a), "cos" => Math.Cos(a), "tan" => Math.Tan(a), "abs" => Math.Abs(a),
                    "floor" => Math.Floor(a), "ceil" => Math.Ceiling(a), "round" => Math.Round(a, MidpointRounding.AwayFromZero),
                    "min" => Math.Min(a, b), "max" => Math.Max(a, b), _ => double.NaN
                };
                return double.IsFinite(value) ? value : Unknown;
            }

            List<object?> ReadArguments(string end)
            {
                var arguments = new List<object?>();
                while (code[position].Text != end)
                {
                    if (code[position].Text == ",") position++;
                    else arguments.Add(Read());
                }
                position++;
                return arguments;
            }

            void Report(string code, string message)
            {
                if (errors.Add(code)) Add(Error, code, message, node);
            }
        }
    }
}
