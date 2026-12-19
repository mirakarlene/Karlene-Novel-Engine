// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Globalization;
using System.Text;

namespace KNE;

public static class LuaLiteral
{
    // Escape bytes that Lua treats specially; JSON escaping is not Lua escaping (e.g. \uXXXX).
    public static string Quote(string value)
    {
        // Most labels and node IDs need only the surrounding quotes. Avoid allocating
        // a builder for every reference in the generated control flow.
        if (!value.AsSpan().ContainsAny(Escapes)) return string.Concat("\"", value, "\"");
        var result = new StringBuilder("\"");
        foreach (char c in value)
        {
            if (c is '\\' or '"') result.Append('\\').Append(c);
            else if (char.IsControl(c))
                result.Append('\\').Append(((int)c).ToString("D3", CultureInfo.InvariantCulture));
            else result.Append(c);
        }

        return result.Append('"').ToString();
    }

    private static readonly System.Buffers.SearchValues<char> Escapes = System.Buffers.SearchValues.Create(
        string.Concat(Enumerable.Range(0, 160).Select(i => (char)i).Where(c => char.IsControl(c) || c is '"' or '\\')));
}
