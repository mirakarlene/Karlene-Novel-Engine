// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json.Serialization;

namespace KNE;

/// <summary>A typed data connection; one output may feed many inputs.</summary>
public sealed record ShaderConnection(string Node, int Output = 0);
/// <summary>Persisted shader block arguments and named input links.</summary>
public sealed class ShaderNodeSettings
{
    /// <summary>Whether a gameplay container enables or removes its referenced effect.</summary>
    public bool Enabled { get; set; } = true;
    public Dictionary<string, ShaderConnection> Inputs { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, double> Values { get; set; } = new(StringComparer.Ordinal);
    public string Name { get; set; } = "parameter";
    public string Target { get; set; } = "scene";
    public string Screen { get; set; } = "";
}
