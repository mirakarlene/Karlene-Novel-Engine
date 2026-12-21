// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Globalization;
using System.IO;
using System.Text.Json;
using NLua;

using static KNE.LuaValues;

namespace KNE;

public sealed partial class LuaRuntime
{
    private void InitializeInlineText()
    {
        Register(nameof(PrepareInlineForLua), "kne_prepare_inline");
        Register(nameof(PrepareInlineDialogueForLua), "kne_prepare_inline_dialogue");
        Register(nameof(InlinePlainForLua), "kne_inline_plain");
        Register(nameof(ReadDialogueSpeedForLua), "kne_dialogue_speed");
        Register(nameof(ApplyDialogueSpeedForLua), "kne_set_dialogue_speed");
        lua!.DoString("""
            kne_inline_known = {}
            for key in pairs(state) do kne_inline_known[key] = true end
            setmetatable(state, {__newindex = function(values, key, value)
                kne_inline_known[key] = true; rawset(values, key, value)
            end})
            function kne_inline_text(text)
                local result = kne_prepare_inline(tostring(text))
                if result[1] ~= '' then error(result[1], 2) end
                return result[0]
            end
            """, "KNE inline text");
        // Lua removes nil keys. Remember declarations from the JSON state before any script runs.
        foreach (var property in project.Engine.InitialState.EnumerateObject())
            lua.DoString("kne_inline_known[" + LuaQuote(property.Name) + "] = true", "KNE inline declarations");
    }

    public string[] PrepareInlineForLua(string source)
    {
        try { return [InlineText.ToMarkup(ResolveInline(source)), ""]; }
        catch (InvalidDataException error) { return ["", "Инлайн-текст: " + error.Message]; }
    }

    /// <summary>Freezes values once per authored line, returning cumulative fragments and logical pauses.</summary>
    public string[] PrepareInlineDialogueForLua(string source, int flags = 0)
    {
        try
        {
            var document = InlineText.Reverse(ResolveInline(source), (flags & 2) != 0, (flags & 4) != 0);
            bool reveal = (flags & 9) != 0;
            var result = new List<string> { "" };
            var pauses = document.Pauses.Where(pause => pause.Seconds != 0).ToArray();
            int start = 0;
            int firstPause = 0;
            for (int i = 0; i <= pauses.Length; i++)
            {
                bool clear = i < pauses.Length;
                if (clear && pauses[i].GetMarker() != "clear") continue;
                int end = clear ? pauses[i].Offset : document.Text.Length;
                int[] elements = reveal ? [.. StringInfo.ParseCombiningCharacters(document.Text[start..end]), end - start] : [];
                string? fullMarkup = reveal ? InlineText.ToMarkup(document, end - start, start) : null;
                for (int j = firstPause; j < i; j++)
                    Fragment(pauses[j].Offset, pauses[j].GetMarker() ?? (pauses[j].Seconds ?? -1).ToString("R", CultureInfo.InvariantCulture));
                if (clear || (i == firstPause ? start < end || start == 0 : pauses[i - 1].Offset != end))
                    Fragment(end, clear ? "clear" : "final");
                start = end;
                firstPause = i + 1;

                void Fragment(int offset, string duration)
                {
                    int count = 0;
                    if (reveal)
                    {
                        int index = Array.BinarySearch(elements, offset - start);
                        count = index < 0 ? ~index : index;
                    }
                    result.Add(fullMarkup ?? InlineText.ToMarkup(document, offset - start, start));
                    result.Add(duration);
                    result.Add(count.ToString(CultureInfo.InvariantCulture));
                    result.Add(Math.Max(0, elements.Length - 1).ToString(CultureInfo.InvariantCulture));
                }
            }
            result.Insert(1, ((result.Count - 1) / 4).ToString(CultureInfo.InvariantCulture));
            return result.ToArray();
        }
        catch (InvalidDataException error) { return ["Инлайн-текст: " + error.Message]; }
    }

    public string InlinePlainForLua(string markup) => InlineText.Parse(markup).Text;

    private InlineTextDocument ResolveInline(string source)
    {
        using var state = lua!["state"] as LuaTable;
        using var known = lua["kne_inline_known"] as LuaTable;
        return InlineText.ParseValues(source, name =>
        {
            if (state == null) return new("{error}", "#FF0000");
            object? value = state[name];
            if (value == null) return new(known?[name] is true ? "{null}" : "{missing}", "#808080");
            if (value is string text) return text.Length == 0 ? new("{null}", "#808080") : new(text);
            if (value is bool flag) return new(flag ? "true" : "false");
            if (value is long or int or double or float)
            {
                double number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                return double.IsFinite(number) ? new(Convert.ToString(value, CultureInfo.InvariantCulture)!) : new("{error}", "#FF0000");
            }
            if (value is LuaTable table)
            {
                using (table)
                    try { int budget = 10000; return new(JsonSerializer.Serialize(ReadInlineState(table, 0, ref budget))); }
                    catch (Exception error) when (error is InvalidDataException or ArgumentException) { return new("{error}", "#FF0000"); }
            }
            return new("{error}", "#FF0000");
        }, alias => visuals.Fonts.ContainsKey(alias));
    }

    private static object ReadInlineState(LuaTable table, int depth, ref int budget)
    {
        if (depth > 16) throw new InvalidDataException("Слишком глубокая таблица или цикл.");
        var map = new Dictionary<string, object?>(); var array = new SortedDictionary<int, object?>();
        foreach (KeyValuePair<object, object> entry in table)
        {
            if (--budget < 0) throw new InvalidDataException("Таблица слишком большая.");
            object? value;
            if (entry.Value is LuaTable nested) { using (nested) value = ReadInlineState(nested, depth + 1, ref budget); }
            else if (entry.Value is double number && !double.IsFinite(number)) throw new InvalidDataException("Неконечное число.");
            else if (entry.Value is null or string or bool or long or int or double) value = entry.Value;
            else throw new InvalidDataException("Неподдерживаемое значение.");
            if (entry.Key is string key) map[key] = value;
            else if (entry.Key is double or long or int)
            {
                double index = Convert.ToDouble(entry.Key, CultureInfo.InvariantCulture);
                if (!double.IsFinite(index) || index != Math.Truncate(index) || index is < 1 or > 10000) throw new InvalidDataException("Некорректный индекс массива.");
                array[(int)index] = value;
            }
            else throw new InvalidDataException("Некорректный ключ.");
        }
        if (array.Count == 0) return map;
        if (map.Count > 0 || array.Keys.Last() != array.Count) throw new InvalidDataException("Смешанная таблица или пропуски в массиве.");
        return array.Values.ToArray();
    }
}
