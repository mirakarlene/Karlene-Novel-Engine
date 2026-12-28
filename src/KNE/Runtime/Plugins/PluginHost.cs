// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using System.IO;
using System.Runtime.ExceptionServices;

namespace KNE;

internal sealed record ApplicationPluginLoad(bool Loaded, bool Blocked = false, string? Warning = null, string? Error = null);

/// <summary>Owns source assemblies and their registrations for exactly one project session.</summary>
internal sealed partial class PluginHost : IDisposable, IAsyncDisposable
{
    private CSharpPluginCompiler? compiler;
    private Action<string, string>? loadWorkerModule;
    private CancellationTokenSource? uiLifetime;
    private volatile bool disposed;
    private readonly object sessionLock = new();
    private ExtensionSession? session;
    private NLua.Lua? editorLua;
    private readonly List<LuaPluginSandbox> sandboxes = [];
    private readonly HashSet<string> managedSources = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DeferredPlugin> deferred = new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string, ApplicationPluginLoad> ApplicationLoads { get; } = new(StringComparer.OrdinalIgnoreCase);
    // Only the editor needs to negotiate a second presentation after loading
    // v1. Keep data from the exact policy-approved source snapshot, never
    // delegates, plugin Types or source text. Player and worker allocate no list.
    private List<PluginDescriptor>? editorRequirements;
    internal IReadOnlyList<PluginDescriptor> EditorRequirements => editorRequirements ?? [];
    internal bool InitializedPlugin { get; private set; }
    private readonly ProjectSecuritySettings policy;
    private readonly string? sandboxMode;
    private readonly ImmutableHashSet<string> disabledSources;
    private readonly PluginRole role;
    // Re-evaluate the process switch and project restrictions at first include too.
    internal PluginPreflight Preflight => new(role, EngineLaunch.PluginsEnabled && policy.AllowPlugins,
        policy.Restricted, PluginSandbox.IsRestricted(sandboxMode), disabledSources);
    internal PluginApi Api { get; }
    internal PluginHost(string directory, bool editor, object engine, string? sandboxMode = null,
        IEnumerable<string>? disabledApplicationPlugins = null, ProjectSecuritySettings? loadedPolicy = null,
        Action<string, string>? loadWorkerModule = null, bool playerSurface = false)
    {
        this.sandboxMode = sandboxMode;
        this.loadWorkerModule = loadWorkerModule;
        // Use the same validated policy for plugin loading and all Lua callbacks of this session.
        policy = loadedPolicy ?? ProjectSecuritySettings.Load(directory);
        Api = new(directory, editor, policy) { Engine = engine };
        disabledSources = ApplicationPluginFiles.Normalize(disabledApplicationPlugins, includeV2: true)
            .ToImmutableHashSet(StringComparer.OrdinalIgnoreCase);
        // A portable player has no GameWindow. Keep worker admission separate
        // even when both processes load the same assembly.
        role = editor ? PluginRole.Editor : playerSurface || Api.IsPlayer ? PluginRole.Player : PluginRole.Worker;
    }
    internal bool Manages(string source) => managedSources.Contains(source);
    internal bool IsDisabled(string source) => disabledSources.Contains(source);
    internal static HashSet<string> ManifestSourcePaths(string directory)
        => PluginFailure.Invoke(directory, "Поиск манифестов плагинов", () => ManifestSourcePathsCore(directory));
    private static HashSet<string> ManifestSourcePathsCore(string directory)
    {
        string folder = PathSafety.ResolveRelative(directory, "plugins"); var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(folder)) return paths;
        foreach (string path in Directory.EnumerateFiles(folder, "*.kneplugin.json").Take(65))
        {
            paths.Add(PluginFailure.Invoke(path, "Чтение манифеста", () =>
            {
                PathSafety.EnsureInside(directory, path);
                return PathSafety.EnsureInside(directory, VisualLua.ResolveTwin(PathSafety.ResolveRelative(directory, PluginMetadata.ReadManifest(path).Source)));
            }));
        }
        return paths;
    }
    // The WPF hosts own a registration lifetime. Worker invocations instead
    // use LuaRuntime's operation-scoped context and execution token.
    internal void LoadUi(CancellationToken token, IEnumerable<string>? applicationPlugins,
        bool includeProjectPlugins = true, bool deferOptIn = false, StartupTrace? trace = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (uiLifetime != null || role == PluginRole.Worker) throw new InvalidOperationException();
        uiLifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        var lifetime = uiLifetime.Token;
        Load(() => new EditorPluginContext(Api, lifetime), lifetime, applicationPlugins, includeProjectPlugins, deferOptIn, trace);
    }

    internal void Load(Func<IPluginContext> context, CancellationToken token = default,
        IEnumerable<string>? applicationPlugins = null, bool includeProjectPlugins = true, bool deferOptIn = false, StartupTrace? trace = null)
        => PluginFailure.Invoke(Api.ProjectDirectory, "Загрузка плагинов", () =>
        {
            LoadCore(context, token, applicationPlugins, includeProjectPlugins, deferOptIn, trace);
            return true;
        });
    private void LoadCore(Func<IPluginContext> context, CancellationToken token,
        IEnumerable<string>? applicationPlugins, bool includeProjectPlugins, bool deferOptIn, StartupTrace? trace)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!Preflight.Enabled)
        {
            foreach (var path in ApplicationPluginFiles.Normalize(applicationPlugins))
                ApplicationLoads[path] = new(false, Blocked: true, Warning: "Загрузка запрещена политикой.");
            return;
        }
        foreach (string source in ApplicationPluginFiles.Normalize(applicationPlugins))
        {
            if (IsDisabled(source)) continue;
            token.ThrowIfCancellationRequested();
            managedSources.Add(source);
            try
            {
                PluginFailure.Invoke(source, "Загрузка плагина", () =>
                {
                    if (Preflight.Access(source) == PluginAccess.Sandbox)
                    {
                        PluginPrivileges.EnsureUserProcess();
                        ApplicationPluginFiles.Validate(source);
                        ApplicationLoads[source] = new(false, Blocked: true, Warning: "Для C# нужен доверенный режим.");
                    }
                    else
                    {
                        var descriptor = LoadSource(source, source, context, null, trace);
                        ApplicationLoads[source] = new(true, Warning: descriptor.MatchesEngine ? null :
                            "Текущая версия KNE вне заявленного диапазона.");
                    }
                    return true;
                });
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                ApplicationLoads[source] = new(false, Error: error.Message);
                throw;
            }
        }
        if (!includeProjectPlugins) return;
        string folder = PathSafety.ResolveRelative(Api.ProjectDirectory, "plugins");
        if (!Directory.Exists(folder)) return;
        string[] manifests;
        using (trace?.Stage("Диск · поиск манифестов плагинов"))
            manifests = Directory.EnumerateFiles(folder, "*.kneplugin.json").OrderBy(p => p, StringComparer.Ordinal).Take(65).ToArray();
        if (manifests.Length > 64) throw new InvalidDataException("Не более 64 расширений проекта.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (string path in manifests)
        {
            token.ThrowIfCancellationRequested(); PluginPrivileges.EnsureUserProcess();
            PluginFailure.Invoke(path, "Загрузка манифеста", () =>
            {
                PluginManifest manifest;
                string source;
                using (trace?.Stage("Диск · " + Path.GetFileName(path)))
                    (manifest, source) = PluginMetadata.ReadProject(Api.ProjectDirectory, path, ids);
                if (managedSources.Add(source) && Preflight.Access(source) is not (PluginAccess.Disabled or PluginAccess.Sandbox))
                {
                    if (deferOptIn && manifest.LoadOnDemand) deferred.Add(source, new(manifest));
                    else LoadSource(source, manifest.Source, context, manifest, trace);
                }
                return true;
            });
        }
    }

    internal bool LoadDeferred(string source, Func<IPluginContext> context, StartupTrace? trace = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!deferred.TryGetValue(source, out var item)) return false;
        item.Failure?.Throw();
        if (item.Started) return true;
        // Mark before executing to prevent a recursive include from attempting
        // registration twice. Faults keep the original plugin diagnostic.
        item.Started = true;
        try { LoadSource(source, item.Manifest.Source, context, item.Manifest, trace); }
        catch (Exception error) { item.Failure = ExceptionDispatchInfo.Capture(error); throw; }
        return true;
    }

    private sealed class DeferredPlugin(PluginManifest manifest)
    {
        internal PluginManifest Manifest { get; } = manifest;
        internal bool Started { get; set; }
        internal ExceptionDispatchInfo? Failure { get; set; }
    }

    private PluginDescriptor LoadSource(string source, string diagnosticPath, Func<IPluginContext> context, PluginManifest? manifest, StartupTrace? trace)
        => PluginFailure.Invoke(diagnosticPath, "Загрузка исходника", () =>
        {
            using var plugin = trace?.Stage("Плагин «" + Path.GetFileName(source) + "»");
            var steps = plugin?.Children;
            PluginInspection inspection;
            using (steps?.Stage("Диск и разбор · исходник и метаданные плагина"))
                inspection = PluginMetadata.Inspect(Api.ProjectDirectory, source, manifest, Preflight, PluginShell.LegacyWpf);
            if (inspection.Access == PluginAccess.Policy && !ScriptPaths.IsLuaPath(source)) policy.DemandCSharp();
            if (inspection.Access != PluginAccess.Allowed)
                throw new InvalidOperationException("Плагин недоступен: " + inspection.Access);

            if (role == PluginRole.Editor)
                (editorRequirements ??= []).Add(inspection.Descriptor!);
            Api.RegisterSource(diagnosticPath, steps,
                () => LoadSourceCore(source, diagnosticPath, context, inspection, steps));
            InitializedPlugin = true;
            return inspection.Descriptor!;
        });

    private void LoadSourceCore(string source, string diagnosticPath, Func<IPluginContext> context, PluginInspection inspection, StartupTrace? trace)
    {
        if (ScriptPaths.IsLuaPath(source))
        {
            string code = VisualLua.PrepareProjectSource(source, inspection.Code!);
            using var execute = trace?.Stage("Lua · выполнение модуля");
            Api.StartupTrace = execute?.Children;
            if (PluginSandbox.IsRestricted(sandboxMode))
            {
                var sandbox = new LuaPluginSandbox(Api, source, PluginSandbox.LuaRights(sandboxMode!, inspection.Permissions));
                sandboxes.Add(sandbox);
                sandbox.Load(code, diagnosticPath);
            }
            else if (loadWorkerModule != null) loadWorkerModule(diagnosticPath, code);
            else
            {
                editorLua ??= new NLua.Lua(); editorLua.State.Encoding = System.Text.Encoding.UTF8;
                var bindings = new LuaBindings(editorLua);
                new LuaPluginModule(Api, bindings, policy.Restricted).Install();
                bindings.ApplyPolicy(policy.Restricted);
                editorLua.DoString(code, "@" + diagnosticPath);
            }
            return;
        }
        policy.DemandCSharp();
        var invocation = context();
        try
        {
            (compiler ??= new(Api)).Execute(diagnosticPath, inspection.Code!, invocation, trace);
        }
        finally { (invocation as IDisposable)?.Dispose(); }
    }
    internal void Execute(string path, string source, IPluginContext context, StartupTrace? trace = null) => PluginFailure.Invoke(path, "Выполнение C#", () =>
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (PluginSandbox.IsRestricted(sandboxMode)) throw new InvalidOperationException("Для C# нужен доверенный режим.");
        policy.DemandCSharp();
        using var plugin = trace?.Stage("Плагин «" + Path.GetFileName(path) + "»");
        Api.RegisterSource(path, plugin?.Children, () => (compiler ??= new(Api)).Execute(path, source, context, plugin?.Children));
        return true;
    });
    // The host and the session retire together. Startup never exposes a
    // partial registry, even when cancellation races with the last module.
    internal async Task<ExtensionSession> OpenV2Async(IEnumerable<string>? manifests = null,
        ExtensionGrants? grants = null, GameCheckpoint? checkpoint = null, CancellationToken token = default,
        IReadOnlyDictionary<string, string>? selected = null,
        IReadOnlyDictionary<string, string>? reviewedSources = null)
    {
        Version? core = null;
#if KNE_LIDARA_HOST
        if (role is PluginRole.Editor or PluginRole.Player) core = Plugins.Sdk.Lidara.LidaraViews.CoreVersion;
#endif
        var catalog = InspectV2(manifests, grants, core, token: token, selected: selected);
        ExtensionSession candidate;
        lock (sessionLock)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (session != null) throw new InvalidOperationException("Сеанс SDK v2 уже создан.");
            session = candidate = new(catalog, Api.ProjectDirectory, policy, checkpoint, reviewedSources);
        }
        try
        {
            await candidate.StartAsync(token).ConfigureAwait(false);
            ObjectDisposedException.ThrowIf(disposed, this);
            return candidate;
        }
        catch
        {
            await candidate.DisposeAsync().ConfigureAwait(false);
            lock (sessionLock) session = null;
            throw;
        }
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return session?.DisposeAsync() ?? ValueTask.CompletedTask;
    }

    public void Dispose()
    {
        lock (sessionLock)
        {
            if (disposed) return;
            disposed = true;
        }
        // Legacy IDisposable callers trigger cancellation without blocking a
        // UI thread. V2 owners await DisposeAsync for full teardown.
        if (session != null) _ = session.DisposeAsync();
        try { uiLifetime?.Cancel(); }
        catch (AggregateException error) { EngineDiagnostics.Trace("Остановка плагинов", error.Message); }
        uiLifetime?.Dispose();
        uiLifetime = null;
        loadWorkerModule = null;
        // A failed deferred include may hold a plugin exception and its stack.
        deferred.Clear();
        editorRequirements = null;
        try { Api.Dispose(); }
        finally
        {
            compiler?.Dispose(); compiler = null;
            editorLua?.Dispose(); editorLua = null;
            foreach (var sandbox in sandboxes) sandbox.Dispose();
            sandboxes.Clear();
        }
    }
}

internal sealed class EditorPluginContext(PluginApi api, CancellationToken cancellationToken = default) : IPluginContext
{
    public PluginApi Api => api;
    public string ProjectDirectory => api.ProjectDirectory;
    public CancellationToken CancellationToken => cancellationToken;
    public object? Get(string name) => throw new InvalidOperationException("Состояние игры доступно только в игровом worker; проверьте Api.IsEditor.");
    public void Set(string name, object? value) => throw new InvalidOperationException("Состояние игры доступно только в игровом worker; проверьте Api.IsEditor.");
    public void Log(string message) => EngineDiagnostics.Trace("Плагин редактора", message);
}
