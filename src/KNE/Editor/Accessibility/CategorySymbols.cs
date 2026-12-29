// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE;

internal static class CategorySymbols
{
    public static string SymbolFor(string group) => group switch { "narrative" => "speech", "logic" => "gear", "visual" => "eye", "audio" => "note", "flows" => "arrows", "calculations" => "calculator", "async" => "branches", "triggers" => "lightning", "configurations" => "sliders", "meta_system" => "terminal", "shaders" => "prism", "plugins" => "puzzle", "lua_flow" => "arrows", "lua_raw" => "terminal", "lua_variables" => "sliders", "lua_tables" => "branches", "lua_functions" => "lightning", "lua_operators" => "calculator", "lua_types" => "prism", "lua_libraries" => "puzzle", "lua_meta" => "gear", _ => "play" };
    internal static readonly IReadOnlyDictionary<string,string> Paths = new Dictionary<string, string> {
            ["speech"] = "M2,3 L22,3 22,17 10,17 5,22 5,17 2,17 Z",
            ["gear"] = "F0 M9,1 L15,1 16,5 19,4 23,9 20,12 23,15 19,20 16,19 15,23 9,23 8,19 5,20 1,15 4,12 1,9 5,4 8,5 Z M12,8 A4,4 0 1 0 12,16 A4,4 0 1 0 12,8 Z",
            ["eye"] = "F0 M1,12 Q12,-3 23,12 Q12,27 1,12 Z M12,7 A5,5 0 1 0 12,17 A5,5 0 1 0 12,7 Z",
            ["note"] = "M8,3 L21,1 21,17 17,21 13,19 14,16 18,15 18,6 10,8 10,20 6,23 2,21 3,18 7,17 Z",
            ["arrows"] = "M1,5 L17,5 13,1 17,1 23,7 17,13 13,13 17,9 1,9 Z M23,19 L7,19 11,23 7,23 1,17 7,11 11,11 7,15 23,15 Z",
            ["calculator"] = "F0 M3,1 L21,1 21,23 3,23 Z M6,4 L18,4 18,9 6,9 Z M6,12 L10,12 10,16 6,16 Z M14,12 L18,12 18,16 14,16 Z M6,18 L10,18 10,21 6,21 Z M14,18 L18,18 18,21 14,21 Z",
            ["branches"] = "M10,1 L14,1 14,8 22,8 22,23 18,23 18,12 6,12 6,23 2,23 2,8 10,8 Z",
            ["lightning"] = "M13,0 L3,14 10,14 8,24 22,9 14,9 17,0 Z",
            ["sliders"] = "M1,5 L7,5 7,2 11,2 11,5 23,5 23,8 11,8 11,11 7,11 7,8 1,8 Z M1,16 L15,16 15,13 19,13 19,16 23,16 23,19 19,19 19,22 15,22 15,19 1,19 Z",
            ["terminal"] = "F0 M1,3 L23,3 23,21 1,21 Z M3,5 L21,5 21,19 3,19 Z M6,7 L12,12 6,17 4,15 8,12 4,9 Z M13,15 L19,15 19,17 13,17 Z",
            ["puzzle"] = "M2,4 L9,4 Q7,-1 12,0 Q17,-1 15,4 L22,4 22,11 Q17,9 18,14 Q17,19 22,17 L22,24 2,24 2,17 Q7,19 6,14 Q7,9 2,11 Z",
            ["prism"] = "M12,1 L23,21 1,21 Z M12,5 L5,18 12,14 19,18 Z",
            ["play"] = "M4,2 L22,12 4,22 Z" };

}
