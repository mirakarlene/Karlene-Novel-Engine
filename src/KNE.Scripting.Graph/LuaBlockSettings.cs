// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

/// <summary>Source fragments and operation metadata for an editable Lua node.</summary>
public sealed record LuaBlockSettings
{
    public string Operation { get; init; } = "raw";
    public string Code { get; init; } = "";
    public string Otherwise { get; init; } = "";
    public string Close { get; init; } = "";
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ElseIf { get; init; }
}
