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
            return LuaInlineText.Fragments(ResolveInline(source), flags);
        }
        catch (InvalidDataException error) { return ["Инлайн-текст: " + error.Message]; }
    }

    public string InlinePlainForLua(string markup) => InlineText.Parse(markup).Text;

    private InlineTextDocument ResolveInline(string source) =>
        LuaInlineText.Resolve(lua!, source, alias => visuals.Fonts.ContainsKey(alias));
}
