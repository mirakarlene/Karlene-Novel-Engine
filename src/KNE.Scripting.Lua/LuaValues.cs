// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text;
using System.Text.Json;
using NLua;

namespace KNE;

public static class LuaValues
{
    public static Dictionary<string, object?> ReadDiagnostics(LuaTable table)
    {
        var result = new Dictionary<string, object?>();
        foreach (KeyValuePair<object, object> entry in table)
        {
            if (entry.Key is not string key) continue;
            if (entry.Value is LuaTable nested)
            {
                using (nested) result[key] = ReadDiagnostics(nested);
            }
            else if (entry.Value is null or bool or string or long or int or double) result[key] = entry.Value;
        }
        return result;
    }

    public static object ReadState(LuaTable table, int depth, bool allowArray = false)
    {
        if (depth > 16) throw new InvalidDataException("state слишком глубокий или содержит цикл.");
        var map = new Dictionary<string, object?>();
        var array = new SortedDictionary<int, object?>();
        foreach (KeyValuePair<object, object> entry in table)
        {
            object? value;
            if (entry.Value is LuaTable nested)
            {
                using (nested) value = ReadState(nested, depth + 1, allowArray: true);
            }
            else if (entry.Value is null or string or bool or long or int or double) value = entry.Value;
            else throw new InvalidDataException("state может содержать только числа, строки, логические значения и вложенные таблицы.");
            if (entry.Key is string key) map[key] = value;
            else if (allowArray && entry.Key is double or long or int)
            {
                double index = Convert.ToDouble(entry.Key, System.Globalization.CultureInfo.InvariantCulture);
                if (!double.IsFinite(index) || index != Math.Truncate(index) || index < 1 || index > 10_000)
                    throw new InvalidDataException("Массив state должен иметь последовательные индексы от 1 до 10000.");
                array[(int)index] = value;
            }
            else throw new InvalidDataException("Ключи state должны быть строками; во вложенном массиве — последовательными числами от 1.");
            if (map.Count + array.Count > 10_000) throw new InvalidDataException("state слишком большой.");
        }
        if (array.Count > 0)
        {
            if (map.Count > 0 || array.Keys.Last() != array.Count)
                throw new InvalidDataException("state не поддерживает смешанные таблицы или массивы с пропущенными индексами.");
            return array.Values.ToArray();
        }
        return map;
    }

    public static string StateLiteral(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", element.EnumerateObject().Select(p => "[" + LuaQuote(p.Name) + "]=" + StateLiteral(p.Value))) + "}",
        JsonValueKind.Array => "{" + string.Join(",", element.EnumerateArray().Select(StateLiteral)) + "}",
        JsonValueKind.String => LuaQuote(element.GetString()!),
        JsonValueKind.Number => element.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => "nil",
        _ => throw new InvalidDataException("Недопустимое значение state.")
    };

    public static string LuaQuote(string text)
    {
        var builder = new StringBuilder("\"");
        foreach (char character in text)
        {
            if (character is '\\' or '"') builder.Append('\\').Append(character);
            else if (character < 32) builder.Append('\\').Append(((int)character).ToString("D3", System.Globalization.CultureInfo.InvariantCulture));
            else builder.Append(character);
        }
        return builder.Append('"').ToString();
    }
}
