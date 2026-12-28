// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using System.IO;
using System.Reflection;
using KNE.Plugins.Sdk;

namespace KNE;

internal sealed partial class PluginHost
{
    // This opt-in route has no v1 fallback. Reading a v2 manifest must never
    // invoke the legacy attribute reader, compile a plugin or register a view.
    internal ExtensionCatalog InspectV2(IEnumerable<string>? applicationManifests = null,
        ExtensionGrants? grants = null, Version? lidaraCoreVersion = null,
        bool includeProject = true, CancellationToken token = default,
        IReadOnlyDictionary<string, string>? selected = null)
    {
        // A retained inspection must not extend the lifetime of a retired
        // window, plugin registry or VM via the policy callback.
        var owner = new WeakReference<PluginHost>(this);
        PluginPreflight Current()
        {
            if (!owner.TryGetTarget(out var host) || host.disposed)
                throw new ObjectDisposedException(nameof(PluginHost));
            host.policy.Validate();
            return host.Preflight;
        }

        var admission = new ExtensionAdmission(Current, policy, PluginSandbox.Normalize(sandboxMode),
            grants, lidaraCoreVersion);
        return ExtensionCatalog.Discover(Api.ProjectDirectory, admission, applicationManifests, includeProject, token, selected);
    }
}

// The host can distinguish identical IDs in different locations and revoke
// grants before first use. These are paths, not a guarantee of content identity.
internal delegate ImmutableHashSet<ExtensionPermission> ExtensionGrants(string manifestPath, string sourcePath, string id);

internal sealed class ExtensionAdmission(Func<PluginPreflight> current, ProjectSecuritySettings policy,
    string mode, ExtensionGrants? grants, Version? lidaraCoreVersion)
{
    // Exported Game.dll uses the project's version. The editor records its
    // own version separately so both hosts enforce exactly the same range.
    internal const string EngineVersionKey = "KNE.EngineVersion";
    internal static Version EngineVersion { get; } =
#if KNE_PLAYER
        Version.Parse(typeof(PluginHost).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == EngineVersionKey).Value!);
#else
        typeof(PluginHost).Assembly.GetName().Version!;
#endif

    internal bool Enabled => current().Enabled;
    internal ExtensionRole Role { get; } = current().Role switch
    {
        PluginRole.Editor => ExtensionRole.Editor,
        PluginRole.Player => ExtensionRole.Player,
        PluginRole.Worker => ExtensionRole.Worker,
        _ => throw new InvalidOperationException("Неизвестная роль хоста.")
    };

    internal bool Disabled(string path) => current().Disabled.Contains(path);

    internal void Demand(ExtensionManifest manifest, string file, string source)
    {
        var access = current();
        if (access.Access(source) != PluginAccess.Allowed || !manifest.Roles.Contains(Role))
            throw new InvalidOperationException($"Плагин {manifest.Id} недоступен для текущего хоста.");
        PluginPrivileges.EnsureUserProcess();
        if (!manifest.SupportsEngine(EngineVersion))
            throw new InvalidOperationException($"Версия KNE вне диапазона плагина {manifest.Id}.");

        // Even a manifest requesting only ExecuteCode cannot make arbitrary
        // C# safe in a restricted project. Unknown sandbox modes fail closed.
        if (source.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            if (mode != PluginSandbox.Trusted)
                throw new InvalidOperationException("Для C# нужен доверенный режим.");
            policy.DemandCSharp();
        }

        if (manifest.Contributions.Any(item => item.AppliesTo(Role) && item.View == ViewMode.Lidara) &&
            manifest.LidaraCoreVersion != lidaraCoreVersion?.ToString())
            throw new InvalidOperationException($"Плагину {manifest.Id} нужна Lidara.UI.Core {manifest.LidaraCoreVersion}.");

        // No callback can enable rights prohibited by the current policy.
        foreach (var right in manifest.Permissions)
        {
            bool prohibited = right switch
            {
                ExtensionPermission.Network => !policy.AllowNetwork || mode == PluginSandbox.Strict,
                ExtensionPermission.FileSystem => mode == PluginSandbox.Strict || policy.FileSystem != "full",
                _ => false
            };
            if (prohibited) throw new InvalidOperationException($"Право {right} запрещено политикой.");
        }
        if (manifest.Permissions.IsEmpty) return;
        var allowed = grants?.Invoke(file, source, manifest.Id);
        foreach (var right in manifest.Permissions)
            if (allowed?.Contains(right) != true)
                throw new InvalidOperationException($"Плагину {manifest.Id} не предоставлено право {right}.");
    }
}
