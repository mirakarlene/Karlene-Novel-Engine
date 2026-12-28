// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Globalization;
using System.Text.RegularExpressions;

namespace KNE;

public static class LuaInitialization
{
    /// <summary>Reads only the first executable statement, preserving source line numbers when removing init.</summary>
    public static (int? Priority, string Source) Declaration(string source)
    {
        int position = 0;
        while (position < source.Length)
        {
            if (char.IsWhiteSpace(source[position]) || source[position] == '\uFEFF') { position++; continue; }
            if (!source.AsSpan(position).StartsWith("--")) break;
            position += 2;
            int delimiter = position + 1;
            if (position < source.Length && source[position] == '[')
                while (delimiter < source.Length && source[delimiter] == '=') delimiter++;
            if (delimiter < source.Length && source[position] == '[' && source[delimiter] == '[')
            {
                string close = "]" + new string('=', delimiter - position - 1) + "]";
                int end = source.IndexOf(close, delimiter + 1, StringComparison.Ordinal);
                if (end < 0) return (null, source); // Lua reports the unclosed comment if this file is executed.
                position = end + close.Length;
            }
            else
            {
                int newline = source.IndexOfAny(['\r', '\n'], position);
                position = newline < 0 ? source.Length : newline + 1;
            }
        }
        if (!source.AsSpan(position).StartsWith("init") ||
            (position + 4 < source.Length && (char.IsLetterOrDigit(source[position + 4]) || source[position + 4] == '_')))
            return (null, source);
        var match = Regex.Match(source[position..], @"^init\s*\(\s*([+-]?\d+)\s*\)");
        if (!match.Success || !int.TryParse(match.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int priority) || priority is < -10000 or > 10000)
            throw new InvalidDataException("init должен быть первым оператором файла: init(целое число от -10000 до 10000).");
        char[] result = source.ToCharArray();
        for (int i = position; i < position + match.Length; i++) if (result[i] is not ('\r' or '\n')) result[i] = ' ';
        return (priority, new string(result));
    }
}
