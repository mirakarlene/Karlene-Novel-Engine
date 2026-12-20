// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

public static class LuaLiteral
{
    // Keep the original API for plugins. Both compilers use the same Lua escaping.
    public static string Quote(string value) => LuaCommands.Quote(value);
}
