// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Globalization;
using System.Text.Json;

namespace KNE;

public sealed record BoundLogic(string? Destination, IReadOnlyList<LogicOperand> Arguments, JsonElement? InitialValues = null);

public static class LogicRules
{
    private static string Key(string value) => LuaSource.IsIdentifier(value) && value.Length <= 80 ? value : throw new ArgumentException("Имя: латинские буквы, цифры и _, без цифры в начале.");
    public static string ValidateOperand(LogicOperand operand)
    {
        if (operand == null || operand.Value == null) throw new ArgumentException("Не задано значение операнда.");
        return operand.Kind switch
        {
            "string" or "null" => operand.Value, "variable" => Key(operand.Value),
            "list" => Key(operand.Value),
            "boolean" => operand.Value is "true" or "false" ? operand.Value : throw new ArgumentException("Bool: true или false."),
            "number" => double.TryParse(operand.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number.ToString("R", CultureInfo.InvariantCulture) : throw new ArgumentException("Требуется конечное число."),
            _ => throw new ArgumentException("Неизвестный тип операнда.")
        };
    }
    public static void ValidateCondition(LogicCondition condition) => ValidateCondition(condition, 0);

    private static void ValidateCondition(LogicCondition condition, int depth)
    {
        if (condition == null || condition.Children == null || depth > 24) throw new ArgumentException("Некорректная группа условий или слишком глубокая вложенность.");
        if (condition.Operator == "compare")
        {
            if (condition.Comparison is not ("==" or "~=" or "<" or ">" or "<=" or ">=")) throw new ArgumentException("Неизвестное сравнение.");
            ValidateOperand(condition.A);
            ValidateOperand(condition.B);
            return;
        }
        if (condition.Operator == "not" && condition.Children.Count == 1)
        {
            ValidateCondition(condition.Children[0], depth + 1);
            return;
        }
        if (condition.Operator is not ("and" or "or") || condition.Children.Count == 0) throw new ArgumentException("AND/OR требуют условия, NOT — ровно одно условие.");
        foreach (var child in condition.Children) ValidateCondition(child, depth + 1);
    }
    private static JsonElement Initial(string source)
    {
        try
        {
            var json = JsonSerializer.Deserialize<JsonElement>(source);
            if (json.ValueKind != JsonValueKind.Array) throw new ArgumentException("Начальные значения — JSON-массив.");
            StateValueRules.ValidateState(json, 0);
            return json;
        }
        catch (Exception e) when (e is JsonException or System.IO.InvalidDataException) { throw new ArgumentException("Начальные значения: " + e.Message, e); }
    }

    // Bind only the operands used by this command, left to right. Drafts may
    // retain invalid, inactive fields from a different operation.
    public static BoundLogic Bind(ScriptNodeKind kind, LogicSettings s, string resultVariable)
    {
        if (s == null) throw new ArgumentException("Не заданы настройки логики.");
        static LogicOperand Name(string key) => new("string", Key(key));
        static LogicOperand Value(LogicOperand operand)
        {
            ValidateOperand(operand);
            return operand;
        }

        if (kind == ScriptNodeKind.CompoundCondition)
        {
            ValidateCondition(s.Condition);
            return new(null, []);
        }
        return kind switch
        {
            ScriptNodeKind.CreateList => new(null, [Name(s.List)], Initial(s.InitialValues)),
            ScriptNodeKind.DeleteList => new(null, [Name(s.List)]),
            ScriptNodeKind.ClearList => new(null, [Name(s.List)]),
            ScriptNodeKind.ListAdd => new(null, [Name(s.List), Value(s.A)]),
            ScriptNodeKind.ListRemove => new(null, [Name(s.List), Value(s.A)]),
            ScriptNodeKind.ListRemoveAt => new(null, [Name(s.List), Value(s.Index)]),
            ScriptNodeKind.ListInsert => new(null, [Name(s.List), Value(s.Index), Value(s.A)]),
            ScriptNodeKind.ListSet => new(null, [Name(s.List), Value(s.Index), Value(s.A)]),
            ScriptNodeKind.ListLength => new(Key(resultVariable), [Name(s.List)]),
            ScriptNodeKind.ListGet => new(Key(resultVariable), [Name(s.List), Value(s.Index)]),
            ScriptNodeKind.ListContains => new(Key(resultVariable), [Name(s.List), Value(s.A)]),
            ScriptNodeKind.ListIndexOf => new(Key(resultVariable), [Name(s.List), Value(s.A)]),
            ScriptNodeKind.ListIsEmpty => new(Key(resultVariable), [Name(s.List)]),
            ScriptNodeKind.ListExists => new(Key(resultVariable), [Name(s.List)]),
            ScriptNodeKind.ListShuffle => new(null, [Name(s.List)]),
            ScriptNodeKind.ListSort => new(null, [Name(s.List)]),
            ScriptNodeKind.ListMerge => new(null, [Name(s.List), Name(s.OtherList)]),
            ScriptNodeKind.ListCopy => new(null, [Name(s.List), Name(s.OtherList)]),
            ScriptNodeKind.ListRandom => new(Key(resultVariable), [Name(s.List)]),
            ScriptNodeKind.StringConcat => new(Key(resultVariable), [Value(s.A), Value(s.B)]),
            ScriptNodeKind.StringLength => new(Key(resultVariable), [Value(s.A)]),
            ScriptNodeKind.StringContains => new(Key(resultVariable), [Value(s.A), Value(s.B)]),
            ScriptNodeKind.StringReplace => new(Key(resultVariable), [Value(s.A), Value(s.B), Value(s.C)]),
            ScriptNodeKind.StringUpper => new(Key(resultVariable), [Value(s.A)]),
            ScriptNodeKind.StringLower => new(Key(resultVariable), [Value(s.A)]),
            ScriptNodeKind.ConvertType => new(Key(resultVariable), [s.Conversion is "number" or "string" or "boolean"
                ? Value(s.A) : throw new ArgumentException("Выберите число, строку или bool.")]),
            ScriptNodeKind.CopyVariable => s.A is { Kind: "variable" }
                ? new(null, [Name(resultVariable), Name(s.A.Value)])
                : throw new ArgumentException("Источник копирования — переменная state."),
            ScriptNodeKind.ResetVariable => new(null, [Name(resultVariable)]),
            _ => throw new ArgumentException("Неизвестный блок логики.")
        };
    }
}
