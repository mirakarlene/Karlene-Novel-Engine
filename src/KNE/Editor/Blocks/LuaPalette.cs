// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE;

internal static class LuaPalette
{
    internal static readonly IReadOnlyList<BlockGroup> Groups =
    [
        new("lua_flow", "Поток выполнения", "#FFFFFF"),
        new("lua_raw", "Исходный код", "#000000"),
        new("lua_variables", "Переменные", "#2563A6"),
        new("lua_tables", "Таблицы", "#228052"),
        new("lua_functions", "Функции и корутины", "#E3B52D"),
        new("lua_operators", "Операторы", "#C65C16"),
        new("lua_types", "Типы данных", "#8246B3"),
        new("lua_libraries", "Встроенные функции", "#BA3846"),
        new("lua_meta", "Метаметоды", "#8B5A35"),
    ];

#if !KNE_NATIVE_EDITOR
    internal static IEnumerable<BlockDefinition> Definitions => LuaCommands.Blocks.Values.Select(Entry)
        .Append(new(ScriptNodeKind.Comment, "lua_raw", "Комментарий", "-- Комментарий", "#000000"))
        .Prepend(new(ScriptNodeKind.Start, "lua_flow", "Начало", "-- Начало Lua-файла", "#FFFFFF"));

    private static BlockDefinition Entry(LuaBlockSpec block) => new(ScriptNodeKind.LuaBlock, block.Category,
        LuaCaptions.Titles[block.Id], block.Shape switch
        {
            LuaBlockShape.Continue => "goto continue_label",
            LuaBlockShape.If => block.Code + "\n    -- условие истинно\nelse\n    -- условие ложно\nend",
            _ when block.HasBody => block.Code + "\n    -- тело\nend",
            _ => block.Code
        }, Groups.Single(group => group.Id == block.Category).Color, LuaOperation: block.Id);
#endif
}
