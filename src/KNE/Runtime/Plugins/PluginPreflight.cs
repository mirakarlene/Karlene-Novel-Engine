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

internal sealed class PluginPreflight(string directory, ProjectSecuritySettings policy, string? sandboxMode,
    IEnumerable<string>? disabled, PluginRole role)
{
    private readonly HashSet<string> disabledSources =
        new(ApplicationPluginFiles.Normalize(disabled), StringComparer.OrdinalIgnoreCase);

    internal bool Enabled => EngineLaunch.PluginsEnabled && policy.AllowPlugins;
    internal bool IsDisabled(string path) => disabledSources.Contains(path);

    // Check access before reading source or parsing C# attributes. The project
    // restriction remains a hard error, unlike skipping C# in a Lua sandbox.
    internal PluginAccess Access(string path)
    {
        if (!Enabled) return PluginAccess.Policy;
        if (IsDisabled(path)) return PluginAccess.Disabled;
        if (Path.GetExtension(path).Equals(".cs", StringComparison.OrdinalIgnoreCase))
        {
            if (PluginSandbox.IsRestricted(sandboxMode)) return PluginAccess.Sandbox;
            if (policy.Restricted) return PluginAccess.Policy;
        }
        return PluginAccess.Allowed;
    }

    internal static (PluginManifest Manifest, string Source) ReadProject(string directory, string path, HashSet<string>? ids = null)
    {
        PathSafety.EnsureInside(directory, path);
        var manifest = PluginMetadata.ReadManifest(path);
        PluginApi.Id(manifest.Id);
        if (ids != null && !ids.Add(manifest.Id)) throw new InvalidDataException("Повторный ID плагина: " + manifest.Id);
        string source = PathSafety.EnsureInside(directory,
            VisualLua.ResolveTwin(PathSafety.ResolveRelative(directory, manifest.Source)));
        if (!ScriptDocument.IsLuaPath(source) && !Path.GetExtension(source).Equals(".cs", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Расширение требует исходный .cs, .lua или .vlua до 8 МБ.");
        return (manifest, source);
    }

    internal PluginInspection InspectProject(string path, PluginShell shell)
    {
        if (!Enabled) return new(PluginAccess.Policy);
        var (manifest, source) = ReadProject(directory, path);
        return Inspect(source, manifest, shell);
    }

    internal PluginInspection Inspect(string source, PluginManifest? project, PluginShell shell)
    {
        var access = Access(source);
        if (access != PluginAccess.Allowed) return new(access);
        PluginPrivileges.EnsureUserProcess();
        if (project == null) ApplicationPluginFiles.Validate(source);
        else
        {
            // A deferred file may have been replaced with a link after discovery.
            PathSafety.EnsureInside(directory, source);
        }

        // Read a bounded snapshot once. In particular, Roslyn inspects the exact
        // text the compiler will receive. Do not execute Lua or compile a graph here.
        string code = ScriptProtection.ReadText(source);
        var attributes = ScriptDocument.IsLuaPath(source) ? null : CSharpPluginMetadata.Parse(code);
        // A v1 C# attribute owner takes precedence over an optional sidecar.
        var manifest = project ?? (attributes == null ? PluginMetadata.ReadSidecar(source) : null);
        var declarations = attributes?.Declarations ?? PluginDeclarations.FromManifest(manifest);
        // v1 identifies application sources by path. Keep equal basenames
        // distinct without publishing a user's absolute path to consumers.
        string id = manifest?.Id ?? "local-" + Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(source.ToUpperInvariant())));
        var descriptor = Describe(id, role, declarations);
        return descriptor.Supports(role, shell)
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
