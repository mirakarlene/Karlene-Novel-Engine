// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Globalization;

namespace KNE;

/// <summary>Checked arithmetic, independent of the target scripting language.</summary>
public abstract record NumericExpression
{
    public sealed record Number(double Value) : NumericExpression;
    public sealed record State(string Name) : NumericExpression;
    public sealed record Local(int Index) : NumericExpression;
    public sealed record Constant(string Name) : NumericExpression;
    public sealed record Operation(string Name, IReadOnlyList<NumericExpression> Arguments) : NumericExpression;
}

public static class CalculationRules
{
    public static IReadOnlyList<string> Constants { get; } = ["pi", "tau", "e", "phi", "half_pi", "sqrt2"];
    private static readonly Dictionary<string, int> Functions = new(StringComparer.Ordinal)
    { ["abs"] = 1, ["sqrt"] = 1, ["sin"] = 1, ["cos"] = 1, ["tan"] = 1, ["floor"] = 1, ["ceil"] = 1, ["round"] = 1,
      ["pow"] = 2, ["mod"] = 2, ["min"] = 2, ["max"] = 2, ["clamp"] = 3, ["lerp"] = 3, ["remap"] = 5 };

    /// <summary>Binds arguments in evaluation order. Weighted values and formula steps retain their row order.</summary>
    public static IReadOnlyList<NumericExpression> Bind(ScriptNodeKind kind, CalculationSettings settings, string result)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!CommandCatalog.IsCalculation(kind) || !LuaSource.IsIdentifier(result)) throw new ArgumentException("Укажите переменную результата: латиница, цифры и _, без цифры в начале.");
        static NumericExpression E(string text) => Parse(text);
        static NumericExpression Op(string name, params NumericExpression[] args) => new NumericExpression.Operation(name, args);
        NumericExpression value;
        switch (kind)
        {
            case ScriptNodeKind.Arithmetic:
                string operation = settings.Operator switch { "+" => "add", "-" => "sub", "*" => "mul", "/" => "div", _ => throw new ArgumentException("Арифметика: выберите +, -, * или /.") };
                value = Op(operation, E(settings.A), E(settings.B)); break;
            case ScriptNodeKind.Modulo: value = Op("mod", E(settings.A), E(settings.B)); break;
            case ScriptNodeKind.Increment: value = Op("add", E(settings.A), new NumericExpression.Number(1)); break;
            case ScriptNodeKind.Decrement: value = Op("sub", E(settings.A), new NumericExpression.Number(1)); break;
            case ScriptNodeKind.Pow: value = Op("pow", E(settings.A), E(settings.B)); break;
            case ScriptNodeKind.Sqrt: value = Op("sqrt", E(settings.A)); break;
            case ScriptNodeKind.Trigonometry:
                if (settings.Function is not ("sin" or "cos" or "tan")) throw new ArgumentException("Тригонометрия: sin, cos или tan.");
                value = Op(settings.Function, E(settings.A)); break;
            case ScriptNodeKind.Absolute: value = Op("abs", E(settings.A)); break;
            case ScriptNodeKind.Clamp: value = Op("clamp", E(settings.A), E(settings.B), E(settings.C)); break;
            case ScriptNodeKind.Round: value = Op("round", E(settings.A)); break;
            case ScriptNodeKind.Floor: value = Op("floor", E(settings.A)); break;
            case ScriptNodeKind.Ceil: value = Op("ceil", E(settings.A)); break;
            case ScriptNodeKind.Lerp: value = Op("lerp", E(settings.A), E(settings.B), E(settings.T)); break;
            case ScriptNodeKind.Remap: value = Op("remap", E(settings.A), E(settings.B), E(settings.C), E(settings.D), E(settings.T)); break;
            case ScriptNodeKind.WeightedRandom:
                if (settings.Weights == null || settings.Weights.Count is < 1 or > 100 || settings.Weights.Any(row => row == null || !double.IsFinite(row.Weight) || row.Weight < 0) || !settings.Weights.Any(row => row.Weight > 0))
                    throw new ArgumentException("Таблица случайности: 1–100 строк, конечные неотрицательные веса, хотя бы один положительный.");
                return settings.Weights.Select(row => E(row.Value)).ToArray();
            case ScriptNodeKind.Constant:
                if (!Constants.Contains(settings.Constant)) throw new ArgumentException("Неизвестная математическая константа.");
                value = new NumericExpression.Constant(settings.Constant); break;
            case ScriptNodeKind.Formula:
                if (settings.FormulaName == null || settings.FormulaName.Length is < 1 or > 120 || settings.Steps == null || settings.Steps.Count is < 1 or > 64)
                    throw new ArgumentException("Формула: имя до 120 символов и от 1 до 64 шагов.");
                var locals = new Dictionary<string, int>(StringComparer.Ordinal);
                var steps = new List<NumericExpression>();
                foreach (var step in settings.Steps)
                {
                    if (step == null || !LuaSource.IsIdentifier(step.Name) || Constants.Contains(step.Name) || step.Name == "state" || locals.ContainsKey(step.Name))
                        throw new ArgumentException("Шагам формулы нужны уникальные имена переменных, отличные от state и констант.");
                    // A step can only reference earlier steps. A forward name still denotes state.
                    steps.Add(new Parser(step.Expression, locals).Parse());
                    locals.Add(step.Name, locals.Count);
                }
                return steps;
            default: throw new ArgumentException("Неизвестный блок вычислений.");
        }
        return [value];
    }

    public static NumericExpression Parse(string expression) => new Parser(expression, null).Parse();

    private sealed class Parser(string text, IReadOnlyDictionary<string, int>? locals)
    {
        private int position, depth, tokens;
        private ArgumentException Invalid() => new("Числовое выражение: ошибка около символа " + (position + 1) + ". Разрешены числа, переменные state, + − * / % ^, скобки и математические функции.");
        private void Space() { while (position < text.Length && char.IsWhiteSpace(text[position])) position++; }
        private bool Take(char value) { Space(); if (position >= text.Length || text[position] != value) return false; position++; if (++tokens > 512) throw Invalid(); return true; }
        public NumericExpression Parse()
        {
            if (text == null || text.Length is < 1 or > 2048) throw new ArgumentException("Выражение: от 1 до 2048 символов.");
            var value = Add(); Space(); if (position != text.Length) throw Invalid(); return value;
        }
        private NumericExpression Add()
        {
            var value = Multiply();
            while (true) { if (Take('+')) value = Op("add", value, Multiply()); else if (Take('-')) value = Op("sub", value, Multiply()); else return value; }
        }
        private NumericExpression Multiply()
        {
            var value = Unary();
            while (true) { if (Take('*')) value = Op("mul", value, Unary()); else if (Take('/')) value = Op("div", value, Unary()); else if (Take('%')) value = Op("mod", value, Unary()); else return value; }
        }
        private NumericExpression Unary()
        {
            if (++depth > 32) throw Invalid();
            try { if (Take('+')) return Unary(); if (Take('-')) return Op("sub", new NumericExpression.Number(0), Unary()); var value = Primary(); return Take('^') ? Op("pow", value, Unary()) : value; }
            finally { depth--; }
        }
        private NumericExpression Primary()
        {
            if (Take('(')) { var value = Add(); if (!Take(')')) throw Invalid(); return value; }
            Space(); int start = position;
            if (++tokens > 512 || position >= text.Length) throw Invalid();
            if (char.IsAsciiDigit(text[position]) || text[position] == '.')
            {
                while (position < text.Length && (char.IsAsciiDigit(text[position]) || text[position] == '.')) position++;
                if (position < text.Length && text[position] is 'e' or 'E') { position++; if (position < text.Length && text[position] is '+' or '-') position++; while (position < text.Length && char.IsAsciiDigit(text[position])) position++; }
                if (!double.TryParse(text[start..position], NumberStyles.Float, CultureInfo.InvariantCulture, out double number) || !double.IsFinite(number)) throw Invalid();
                return new NumericExpression.Number(number);
            }
            while (position < text.Length && (char.IsAsciiLetterOrDigit(text[position]) || text[position] == '_')) position++;
            if (start == position) throw Invalid();
            string name = text[start..position];
            if (Take('('))
            {
                if (!Functions.TryGetValue(name, out int count)) throw Invalid();
                var args = new List<NumericExpression>(); for (int i = 0; i < count; i++) { if (i > 0 && !Take(',')) throw Invalid(); args.Add(Add()); }
                if (!Take(')')) throw Invalid(); return Op(name, args.ToArray());
            }
            if (name == "state")
            {
                if (!Take('.')) throw Invalid(); Space(); start = position;
                while (position < text.Length && (char.IsAsciiLetterOrDigit(text[position]) || text[position] == '_')) position++;
                name = text[start..position];
                if (!LuaSource.IsIdentifier(name)) throw Invalid();
                return new NumericExpression.State(name);
            }
            if (!LuaSource.IsIdentifier(name)) throw Invalid();
            if (locals != null && locals.TryGetValue(name, out int index)) return new NumericExpression.Local(index);
            if (Constants.Contains(name)) return new NumericExpression.Constant(name);
            return new NumericExpression.State(name);
        }
        private static NumericExpression Op(string name, params NumericExpression[] args) => new NumericExpression.Operation(name, args);
    }
}
