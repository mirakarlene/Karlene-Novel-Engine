// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

global using ProjectSecuritySettings = KNE.NativePolicy;
global using PluginRole = KNE.Plugins.Sdk.ExtensionRole;
global using VisualLua = KNE.ExtensionSource;

using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KNE;

// These values come from the project. They can narrow the local grant,
// never supply a missing permission or turn on trusted execution.
internal sealed record NativePolicy
{
    [JsonPropertyName("allow_plugins")] public bool AllowPlugins { get; init; } = true;
    [JsonPropertyName("allow_network")] public bool AllowNetwork { get; init; } = true;
    [JsonPropertyName("file_system")] public string FileSystem { get; init; } = "full";

    internal static Version Version => Version.Parse(Assembly.GetEntryAssembly()?
        .GetCustomAttributes<AssemblyMetadataAttribute>().SingleOrDefault(a => a.Key == ExtensionAdmission.EngineVersionKey)?.Value
        ?? typeof(NativePolicy).Assembly.GetName().Version!.ToString());

    internal static NativePolicy Load(string root)
    {
        string path = PathSafety.ResolveRelative(root, "engine/security.json");
        if (!File.Exists(path)) return new();
        if (new FileInfo(path).Length > 65536) throw new InvalidDataException("Слишком большой engine/security.json.");
        var policy = JsonSerializer.Deserialize<NativePolicy>(File.ReadAllBytes(path),
            new JsonSerializerOptions { AllowDuplicateProperties = false, PropertyNameCaseInsensitive = true });
        return policy?.FileSystem is "full" or "project" ? policy : throw new InvalidDataException("Некорректный engine/security.json.");
    }

    internal void DemandCSharp()
    {
        if (!AllowPlugins || !AllowNetwork || FileSystem != "full")
            throw new InvalidOperationException("Политика проекта запрещает C#.");
    }
}

internal enum PluginAccess { Allowed, Disabled }
internal sealed record PluginPreflight(PluginRole Role, bool Enabled, ImmutableHashSet<string> Disabled)
{
    internal PluginAccess Access(string path) => Enabled && !Disabled.Contains(path) ? PluginAccess.Allowed : PluginAccess.Disabled;
}

internal static class PluginSandbox
{
    internal const string Trusted = "trusted", Strict = "strict", Limited = "limited";
}

internal static class PluginPrivileges
{
    internal static void EnsureUserProcess()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var identity = WindowsIdentity.GetCurrent();
        if (new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            throw new InvalidOperationException("Для расширений запустите KNE без прав администратора.");
    }
}

internal static class PluginAssemblyLifetime
{
    // The native hosts have no WPF type registry to clean up.
    internal static void Unload(AssemblyLoadContext loader, Assembly? assembly) => loader.Unload();
}

internal static class EngineDiagnostics
{
    internal static void Trace(string stage, string message) => System.Diagnostics.Trace.WriteLine(stage + " · " + message);
}

internal static class ExtensionSource
{
    internal static string PrepareProjectSource(string path, string code)
    {
        if (!ScriptPaths.IsVisualLuaPath(path)) return code;
        var graph = GraphDocument.Parse(code);
        if (!graph.IsVisualLua) throw new InvalidDataException("Для .vlua нужна блок-схема Visual Lua.");
        return VisualLuaCompiler.Compile(graph);
    }

    internal static string ResolveTwin(string path)
    {
        if (File.Exists(path) || !ScriptPaths.IsLuaPath(path)) return path;
        string twin = Path.ChangeExtension(path, ScriptPaths.IsVisualLuaPath(path) ? ".lua" : ".vlua");
        return File.Exists(twin) ? twin : path;
    }
}
