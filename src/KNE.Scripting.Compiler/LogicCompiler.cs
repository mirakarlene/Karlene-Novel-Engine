// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json;

namespace KNE;

/// <summary>Compiles typed logic operands; arbitrary Lua expressions are never interpolated.</summary>
public static class LogicCompiler
{
    public static bool IsLogic(ScriptNodeKind kind) => CommandCatalog.IsLogic(kind);
    public static string Label(ScriptNodeKind kind) => kind switch
    {
        ScriptNodeKind.CreateList => "Создать массив", ScriptNodeKind.DeleteList => "Удалить массив", ScriptNodeKind.ClearList => "Очистить массив",
        ScriptNodeKind.ListAdd => "Добавить элемент", ScriptNodeKind.ListRemove => "Удалить элемент", ScriptNodeKind.ListRemoveAt => "Удалить по индексу",
        ScriptNodeKind.ListInsert => "Вставить по индексу", ScriptNodeKind.ListSet => "Заменить по индексу", ScriptNodeKind.ListLength => "Длина массива",
        ScriptNodeKind.ListGet => "Получить по индексу", ScriptNodeKind.ListContains => "Проверить наличие", ScriptNodeKind.ListIndexOf => "Найти индекс",
        ScriptNodeKind.ListIsEmpty => "Проверить пустоту", ScriptNodeKind.ListShuffle => "Перемешать", ScriptNodeKind.ListSort => "Отсортировать",
        ScriptNodeKind.ListMerge => "Объединить массивы", ScriptNodeKind.ListCopy => "Скопировать массив", ScriptNodeKind.ListExists => "Существует ли массив",
        ScriptNodeKind.ListRandom => "Случайный выбор из списка", ScriptNodeKind.CompoundCondition => "Составные условия",
        ScriptNodeKind.StringConcat => "Конкатенация", ScriptNodeKind.StringLength => "Длина строки", ScriptNodeKind.StringContains => "Поиск подстроки",
        ScriptNodeKind.StringReplace => "Замена значения", ScriptNodeKind.StringUpper => "Верхний регистр", ScriptNodeKind.StringLower => "Нижний регистр",
        ScriptNodeKind.ConvertType => "Приведение типов", ScriptNodeKind.CopyVariable => "Копировать переменную", ScriptNodeKind.ResetVariable => "Очистить переменную", _ => throw new ArgumentException("Неизвестный блок логики.")
    };
    private static string Quote(string value) => LuaLiteral.Quote(value);
    public static string Operand(LogicOperand operand)
    {
        string value = LogicRules.ValidateOperand(operand);
        return operand.Kind switch
        {
            "string" => Quote(value),
            "null" => "nil",
            "variable" => "state[" + Quote(value) + "]",
            _ => value
        };
    }

    public static string CompileCondition(LogicCondition condition)
    {
        LogicRules.ValidateCondition(condition);
        return Condition(condition);
    }

    private static string Condition(LogicCondition condition) => condition.Operator switch
    {
        "compare" => "kne_logic_compare(" + Quote(condition.Comparison) + "," + Operand(condition.A) + "," + Operand(condition.B) + ")",
        "not" => "(not " + Condition(condition.Children[0]) + ")",
        _ => "(" + string.Join(" " + condition.Operator + " ", condition.Children.Select(Condition)) + ")"
    };

    private static string Literal(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Array => "{" + string.Join(",", e.EnumerateArray().Select(Literal)) + "}",
        JsonValueKind.Object => "{" + string.Join(",", e.EnumerateObject().Select(p => "[" + Quote(p.Name) + "]=" + Literal(p.Value))) + "}",
        JsonValueKind.String => Quote(e.GetString()!), JsonValueKind.True => "true", JsonValueKind.False => "false", JsonValueKind.Number => e.GetRawText(), _ => throw new ArgumentException("Неизвестное значение.")
    };

    public static string Compile(ScriptNodeKind kind, LogicSettings s, string resultVariable)
    {
        var command = LogicRules.Bind(kind, s, resultVariable);
        if (kind == ScriptNodeKind.CompoundCondition) return Condition(s.Condition);
        string function = kind switch
        {
            ScriptNodeKind.CreateList => "create_list",
            ScriptNodeKind.DeleteList => "delete_list",
            ScriptNodeKind.ClearList => "clear_list",
            ScriptNodeKind.ListAdd => "list_add",
            ScriptNodeKind.ListRemove => "list_remove",
            ScriptNodeKind.ListRemoveAt => "list_remove_at",
            ScriptNodeKind.ListInsert => "list_insert",
            ScriptNodeKind.ListSet => "list_set",
            ScriptNodeKind.ListLength => "list_length",
            ScriptNodeKind.ListGet => "list_get",
            ScriptNodeKind.ListContains => "list_contains",
            ScriptNodeKind.ListIndexOf => "list_index_of",
            ScriptNodeKind.ListIsEmpty => "list_is_empty",
            ScriptNodeKind.ListExists => "list_exists",
            ScriptNodeKind.ListShuffle => "list_shuffle",
            ScriptNodeKind.ListSort => "list_sort",
            ScriptNodeKind.ListMerge => "list_merge",
            ScriptNodeKind.ListCopy => "list_copy",
            ScriptNodeKind.ListRandom => "list_random",
            ScriptNodeKind.StringConcat => "string_concat",
            ScriptNodeKind.StringLength => "string_length",
            ScriptNodeKind.StringContains => "string_contains",
            ScriptNodeKind.StringReplace => "string_replace",
            ScriptNodeKind.StringUpper => "string_upper",
            ScriptNodeKind.StringLower => "string_lower",
            ScriptNodeKind.ResetVariable => "reset_variable",
            ScriptNodeKind.ConvertType => s.Conversion switch { "number" => "to_number", "string" => "to_string", _ => "to_bool" },
            ScriptNodeKind.CopyVariable => "copy_variable",
            _ => throw new ArgumentException("Неизвестный блок логики.")
        };
        var args = command.Arguments.Select(Operand);
        if (command.InitialValues is { } initial) args = args.Append(Literal(initial));
        string prefix = command.Destination == null ? "" : "state[" + Quote(command.Destination) + "] = ";
        return prefix + function + "(" + string.Join(",", args) + ")";
    }
}
