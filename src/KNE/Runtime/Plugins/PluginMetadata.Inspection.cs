// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;

namespace KNE;

internal sealed partial record PluginMetadata
{
    internal static (PluginManifest Manifest, string Source) ReadProject(string directory, string path, HashSet<string>? ids = null)
    {
        PathSafety.EnsureInside(directory, path);
        var manifest = ReadManifest(path);
        PluginNodeSettings.ValidateId(manifest.Id);
        if (ids != null && !ids.Add(manifest.Id)) throw new InvalidDataException("Повторный ID плагина: " + manifest.Id);
        string source = PathSafety.EnsureInside(directory,
            VisualLua.ResolveTwin(PathSafety.ResolveRelative(directory, manifest.Source)));
        if (!ScriptPaths.IsLuaPath(source) && !Path.GetExtension(source).Equals(".cs", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Расширение требует исходный .cs, .lua или .vlua до 8 МБ.");
        return (manifest, source);
    }

    internal static PluginInspection InspectProject(string directory, string path, PluginPreflight policy, PluginShell shell)
    {
        if (!policy.Enabled) return new(PluginAccess.Policy);
        var (manifest, source) = ReadProject(directory, path);
        return Inspect(directory, source, manifest, policy, shell);
    }

    internal static PluginInspection Inspect(string directory, string source, PluginManifest? project,
        PluginPreflight policy, PluginShell shell)
    {
        var access = policy.Access(source);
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
        var attributes = ScriptPaths.IsLuaPath(source) ? null : CSharpPluginMetadata.Parse(code);
        // A v1 C# attribute owner takes precedence over an optional sidecar.
        var manifest = project ?? (attributes == null ? ReadSidecar(source) : null);
        var declarations = attributes?.Declarations ?? PluginDeclarations.FromManifest(manifest);
        // v1 identifies application sources by path. Keep equal basenames
        // distinct without publishing a user's absolute path to consumers.
        string id = manifest?.Id ?? "local-" + Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(source.ToUpperInvariant())));
        return policy.Decide(id, declarations, code, shell);
    }
}
