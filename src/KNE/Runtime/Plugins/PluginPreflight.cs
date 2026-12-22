// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using System.IO;

namespace KNE;

internal enum PluginAccess { Allowed, Disabled, Policy, Sandbox, Incompatible }

/// <summary>Short-lived input to the v1 executor. Only Descriptor crosses the host boundary.</summary>
internal sealed record PluginInspection(PluginAccess Access, PluginDescriptor? Descriptor = null,
    PluginPermission? Permissions = null, string? Code = null);

/// <summary>One policy snapshot per check. No file IO, process inspection, or SDK callbacks.</summary>
internal readonly record struct PluginPreflight(PluginRole Role, bool Enabled, bool Restricted,
    bool Sandbox, ImmutableHashSet<string> Disabled)
{
    // Check access before reading source or parsing C# attributes. The project
    // restriction remains a hard error, unlike skipping C# in a Lua sandbox.
    internal PluginAccess Access(string path)
    {
        if (!Enabled) return PluginAccess.Policy;
        if (Disabled.Contains(path)) return PluginAccess.Disabled;
        if (Path.GetExtension(path).Equals(".cs", StringComparison.OrdinalIgnoreCase))
        {
            if (Sandbox) return PluginAccess.Sandbox;
            if (Restricted) return PluginAccess.Policy;
        }
        return PluginAccess.Allowed;
    }

    internal PluginInspection Decide(string id, PluginDeclarations declarations, string code, PluginShell shell)
    {
        var descriptor = Describe(id, Role, declarations);
        return descriptor.Supports(Role, shell)
            ? new(PluginAccess.Allowed, descriptor, declarations.Permissions, code)
            : new(PluginAccess.Incompatible, descriptor);
    }

    internal static PluginDescriptor Describe(string id, PluginRole role, PluginDeclarations declarations)
    {
        var contributions = declarations.Contributions?.ToImmutableDictionary(StringComparer.Ordinal)
            ?? ImmutableDictionary<string, int>.Empty;
        // A v1 count proves a WPF factory is expected. Zero or omitted counts
        // do not rule out dynamic registration. UI permissions are independent.
        bool wpf = contributions.GetValueOrDefault("tabs") > 0 || contributions.GetValueOrDefault("screens") > 0;
        return new(id, PluginDescriptor.CurrentSchema, role, contributions,
            wpf ? PluginRequirements.Wpf : PluginRequirements.Unknown, declarations.IsCompatible);
    }
}
