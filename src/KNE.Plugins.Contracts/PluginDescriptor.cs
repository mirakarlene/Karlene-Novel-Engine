// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;

namespace KNE;

public enum PluginRole { Editor, Player, Worker }
public enum PluginRequirements { Unknown, Portable, Wpf }
public enum PluginShell { LegacyWpf, Portable }

/// <summary>Detached description for one role. SchemaVersion versions this value,
/// independently of the manifest accepted by the host. It grants no permissions.</summary>
public sealed record PluginDescriptor(string Id, int SchemaVersion, PluginRole Role,
    ImmutableDictionary<string, int> Contributions, PluginRequirements Requirements, bool MatchesEngine)
{
    public const int CurrentSchema = 1;

    /// <summary>A version range mismatch is advisory in v1. Only a complete description
    /// can select a portable shell. Worker registrations may also create views later.</summary>
    public bool Supports(PluginRole role, PluginShell shell) =>
        SchemaVersion == CurrentSchema && !string.IsNullOrWhiteSpace(Id) &&
        Role == role && Enum.IsDefined(role) && Contributions != null && shell switch
        {
            PluginShell.LegacyWpf => Enum.IsDefined(Requirements),
            PluginShell.Portable => Requirements == PluginRequirements.Portable &&
                Contributions.GetValueOrDefault("tabs") == 0 && Contributions.GetValueOrDefault("screens") == 0,
            _ => false
        };
}
