// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Globalization;
using System.IO;
using System.Text.Json;
using NLua;

using static KNE.LuaValues;

namespace KNE;

// Both hosts must emit the same logical pauses, glyph counts and state
// substitutions. Replay checks the resulting frame across process boundaries.
internal static class LuaInlineText
{
    // Translate before discarding the Lua event. Both players must use the
    // authored page boundaries and count graphemes rather than UTF-16 units.
    internal static (string Text, int? Prefix, int? Suffix, DialogueReveal? Reveal)? TranslatePage(
        LuaTable value, string source, string text, Func<string, InlineTextDocument> resolve,
        string frameText, int? prefix, int? suffix, DialogueReveal? reveal)
    {
        int flags = Convert.ToInt32(value["source_flags"]);
        int page = Convert.ToInt32(value["source_page"] ?? 1);
        var authored = InlineText.Reverse(resolve(source), (flags & 2) != 0, (flags & 4) != 0);
        var translation = InlineText.Reverse(resolve(text), (flags & 2) != 0, (flags & 4) != 0);
        // Clearing is part of the authored flow. A translation with missing
        // page separators cannot safely substitute text into the current page.
        if (authored.Pauses.Count(pause => pause.GetMarker() == "clear") != translation.Pauses.Count(pause => pause.GetMarker() == "clear"))
            return null;
        var localized = InlineText.Page(translation, page);
        if (localized == null) return null;
        string markup = InlineText.ToMarkup(localized);
        int length = StringInfo.ParseCombiningCharacters(localized.Text).Length;
        int originalLength = Math.Max(1, StringInfo.ParseCombiningCharacters(InlineText.Parse(frameText).Text).Length);
        if (reveal == null && prefix == null && suffix == null)
        {
            int fullLength = Math.Max(1, StringInfo.ParseCombiningCharacters(InlineText.Page(authored, page)?.Text ?? "").Length);
            if (originalLength < fullLength)
            {
                int[] elements = [.. StringInfo.ParseCombiningCharacters(localized.Text), localized.Text.Length];
                markup = InlineText.ToMarkup(localized, elements[Scale(originalLength, length, fullLength)]);
            }
        }
        static int Scale(int count, int size, int original) => (int)Math.Round(Math.Clamp((double)count / original, 0, 1) * size);
        int Map(int count) => Scale(count, length, originalLength);
        return (markup, prefix is int p ? Map(p) : null, suffix is int s ? Map(s) : null,
            reveal == null ? null : reveal with { First = Map(reveal.First), Last = Map(reveal.Last) });
    }

    internal static string[] Fragments(InlineTextDocument source, int flags)
    {
        var document = InlineText.Reverse(source, (flags & 2) != 0, (flags & 4) != 0);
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

    internal static InlineTextDocument Resolve(LuaMachine lua, string source, Func<string,bool> hasFont)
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
        }, hasFont);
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
