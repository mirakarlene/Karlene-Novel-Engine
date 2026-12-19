// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace KNE;

/// <summary>Saved alongside the graph so missing extensions never destroy its parameters or connections.</summary>
public sealed class PluginNodeSettings
{
    public string BlockId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Icon { get; set; } = "◇";
    public string Color { get; set; } = "#7C5CFF";
    public string[] Inputs { get; set; } = ["Вход"];
    public JsonObject Parameters { get; set; } = new();
    public static void ValidateId(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (id.Length > 160 || !Regex.IsMatch(id, "^[A-Za-z_][A-Za-z0-9_.:-]*$", RegexOptions.CultureInvariant))
            throw new ArgumentException("ID: латиница, цифры, _, ., :, -; без пробелов.");
    }

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(BlockId)) throw new ArgumentException("Укажите ID блока плагина.");
        ValidateId(BlockId);
        if (Title == null || Title.Length > 200 || Icon == null || Icon.Length > 32 || Color == null || !Regex.IsMatch(Color, "^#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$")) throw new ArgumentException("Некорректное оформление блока плагина.");
        if (Inputs == null || Inputs.Length > 20 || Inputs.Any(p => string.IsNullOrWhiteSpace(p) || p.Length > 80) || Inputs.Distinct().Count() != Inputs.Length) throw new ArgumentException("Некорректные входные порты блока плагина.");
        if (Parameters == null || Parameters.Count > 32 || Parameters.ToJsonString().Length > 1024 * 1024) throw new ArgumentException("Некорректные параметры блока плагина.");
    }
}
