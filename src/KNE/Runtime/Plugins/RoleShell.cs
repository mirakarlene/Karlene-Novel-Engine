// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

// Only factories are negotiated here. Never catch a failed game start or a
// plugin callback and try a second implementation against a mutated project.
internal readonly record struct RoleShell<T>(PluginShell Shell, T Factory, string? Reason)
{
    internal static RoleShell<T> Select(PluginRole role, IReadOnlyList<PluginDescriptor>? requirements,
        Func<T>? wpf, Func<T>? portable = null)
    {
        if (role is not (PluginRole.Player or PluginRole.Editor))
            throw new ArgumentOutOfRangeException(nameof(role));

        // A missing inventory includes dynamically loaded v1 code. An explicit
        // empty inventory means the caller has ruled out such registrations.
        string? reason = requirements == null ? "unknown-inventory" : null;
        if (requirements != null)
        {
            foreach (var item in requirements)
            {
                if (item.Role != role && !(role == PluginRole.Player && item.Role == PluginRole.Worker) ||
                    !item.Supports(item.Role, PluginShell.LegacyWpf))
                    throw new NotSupportedException($"invalid-descriptor: {item.Id}");
                if (!item.Supports(item.Role, PluginShell.Portable))
                    reason ??= (item.Requirements == PluginRequirements.Unknown ? "unknown-v1: " : "requires-wpf: ") + item.Id;
            }
        }

        if (reason == null && portable != null)
        {
            // A factory whose surface is unavailable releases partial resources
            // before reporting this specific failure. Cancellation must propagate.
            try { return new(PluginShell.Portable, portable(), null); }
            catch (NotSupportedException error) when (wpf != null)
            {
                reason = "unavailable: " + error.Message;
            }
        }
        if (wpf == null) throw new NotSupportedException(reason ?? "missing-shell");
        return new(PluginShell.LegacyWpf, wpf(), reason);
    }
}
