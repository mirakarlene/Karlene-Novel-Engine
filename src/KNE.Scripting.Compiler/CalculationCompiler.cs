// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Globalization;

namespace KNE;

/// <summary>Compiles a bounded arithmetic language into checked Lua operations, never arbitrary Lua code.</summary>
public static class CalculationCompiler
{
    public static bool IsCalculation(ScriptNodeKind kind) => CommandCatalog.IsCalculation(kind);
    public static IReadOnlyList<string> Constants => CalculationRules.Constants;

    public static string Compile(ScriptNodeKind kind, CalculationSettings settings, string result)
    {
        var expressions = CalculationRules.Bind(kind, settings, result);
        if (kind == ScriptNodeKind.Formula)
        {
            var lines = expressions.Select((step, index) => $"local __kne_f{index} = {Render(step)}");
            return "do " + string.Join("; ", lines) + "; state[\"" + result + "\"] = __kne_f" + (expressions.Count - 1) + " end";
        }

        string value = kind == ScriptNodeKind.WeightedRandom
            ? "kne_weighted_number({" + string.Join(",", expressions.Select((expression, index) =>
                "{" + Render(expression) + "," + settings.Weights[index].Weight.ToString("R", CultureInfo.InvariantCulture) + "}")) + "})"
            : Render(expressions[0]);
        return "state[\"" + result + "\"] = " + value;
    }

    public static string Expression(string expression) => Render(CalculationRules.Parse(expression));

    private static string Render(NumericExpression expression) => expression switch
    {
        NumericExpression.Number number => number.Value.ToString("R", CultureInfo.InvariantCulture),
        NumericExpression.State state => $"kne_math_value(state[\"{state.Name}\"], \"{state.Name}\")",
        NumericExpression.Local local => "__kne_f" + local.Index,
        NumericExpression.Constant constant => $"kne_math_constant('{constant.Name}')",
        NumericExpression.Operation op => $"kne_math_op('{op.Name}', {string.Join(", ", op.Arguments.Select(Render))})",
        _ => throw new ArgumentOutOfRangeException(nameof(expression))
    };
}
