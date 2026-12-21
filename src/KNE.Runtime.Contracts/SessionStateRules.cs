// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json;

namespace KNE;

/// <summary>Shared validation of JSON values entering the runtime from storage.</summary>
public static class SessionStateRules
{
    public const int MaximumActions = 10_000;

    public static void ValidateValue(JsonElement value, bool allowNull = false) =>
        StateValueRules.ValidateState(value, 0, allowNull);

    // Check named lists at restore time. Older slots can omit the entire list table.
    public static void ValidateLists(JsonElement lists)
    {
        foreach (var pair in lists.EnumerateObject())
        {
            if (pair.Value.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("Сохранение списка требует JSON-массив.");
            ValidateValue(pair.Value);
        }
    }
}
