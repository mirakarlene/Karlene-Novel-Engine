// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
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

internal sealed partial class CSharpPluginCompiler(PluginApi? owner = null) : IDisposable
{
    private readonly Dictionary<string, CompiledPlugin<IKnePlugin>> cache = new(StringComparer.Ordinal);
    private static readonly Lazy<MetadataReference[]> References = new(CreateReferences);

    public void Execute(string relativePath, string source, IPluginContext context, StartupTrace? trace = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        context.CancellationToken.ThrowIfCancellationRequested();
        string key = relativePath + ":" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
        if (!cache.TryGetValue(key, out var plugin))
        {
            plugin = Compile<IKnePlugin>(relativePath, source, context.CancellationToken, trace);
            cache.Add(key, plugin);
            // Register before Execute so a partial registration is also cleaned up.
            if (owner != null && plugin.Instance is IDisposable resource) owner.Own(resource);
        }
        using var execute = trace?.Stage("Вызов IKnePlugin.Execute");
        var api = trace == null ? null : context.Api;
        var priorTrace = api?.StartupTrace;
        if (api != null) api.StartupTrace = execute?.Children;
        try { plugin.Instance.Execute(context); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            throw new PluginSourceException(relativePath, FindLine(error, relativePath),
                "Ошибка C#-плагина: " + error.Message, error);
        }
        finally { if (api != null) api.StartupTrace = priorTrace; }
    }

    private static MetadataReference[] CreateReferences()
    {
        var paths = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            // Roslyn needs the defining assembly as well as the host's type forwarder.
            .Append(typeof(IKnePlugin).Assembly.Location)
            .Append(typeof(PluginDescriptor).Assembly.Location)
            .Append(typeof(PathSafety).Assembly.Location)
            .Append(typeof(StoryAction).Assembly.Location)
            .Append(typeof(ResourcePaths).Assembly.Location)
            .Append(typeof(ScriptNodeKind).Assembly.Location)
            .Append(typeof(ScriptCompiler).Assembly.Location)
            .Append(typeof(ShaderCompiler).Assembly.Location)
            .Append(typeof(LuaSource).Assembly.Location)
            .Append(typeof(ProjectConfiguration).Assembly.Location)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        return paths.Select(ReadReference).ToArray();
    }

    private bool disposed;
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var plugin in cache.Values)
        {
            try
            {
                if (owner == null && plugin.Instance is IDisposable resource) resource.Dispose();
            }
            catch (Exception error) { EngineDiagnostics.Trace("Освобождение плагина", error.Message); }
            finally { PluginAssemblyLifetime.Unload(plugin.Context, plugin.Instance.GetType().Assembly); }
        }
        cache.Clear();
    }

}

internal sealed partial class ExtensionSession
{
    internal Task<GameCheckpoint> CaptureCheckpointAsync(GameCheckpoint checkpoint, CancellationToken token = default)
    {
        var state = checkpoint.State.Clone();
        return RunAsync(ct =>
        {
            // Serialize on the callback lane so a save cannot observe a
            // partially updated turn. Do not initialize modules to save them.
            ct.ThrowIfCancellationRequested();
            return ValueTask.FromResult(checkpoint with { State = ExtensionSnapshot.Merge(state, snapshots) });
        }, token);
    }

    // Replay reconstructs the script position from its initial state. Apply
    // saved module snapshots afterwards, without replaying save callbacks.
    internal Task RestoreSnapshotsAsync(GameCheckpoint checkpoint, bool preserveUnknown, CancellationToken token)
        => RunAsync(ct =>
        {
            var saved = ExtensionSnapshot.Read(checkpoint.State);
            ct.ThrowIfCancellationRequested();
            snapshots.Clear();
            foreach (var (id,value) in saved)
                if (preserveUnknown || Catalog.Entries.Any(e => e.Manifest.Id == id))
                    snapshots.Add(id,value);
            return ValueTask.FromResult(true);
        },token);
}
