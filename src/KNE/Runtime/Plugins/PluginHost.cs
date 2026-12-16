// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;

namespace KNE;

internal sealed record ApplicationPluginLoad(bool Loaded, bool Blocked = false, string? Warning = null, string? Error = null);

/// <summary>Owns source assemblies and their registrations for exactly one project session.</summary>
internal sealed class PluginHost : IDisposable
{
    private readonly CSharpPluginCompiler compiler = new();
    private NLua.Lua? editorLua;
    private readonly List<LuaPluginSandbox> sandboxes = [];
    private readonly HashSet<string> managedSources = new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string, ApplicationPluginLoad> ApplicationLoads { get; } = new(StringComparer.OrdinalIgnoreCase);
    private readonly ProjectSecuritySettings policy;
    private readonly string? sandboxMode;
    private readonly HashSet<string> disabledApplicationPlugins;
    internal PluginApi Api { get; }
    internal PluginHost(string directory, bool editor, object engine, string? sandboxMode = null,
        IEnumerable<string>? disabledApplicationPlugins = null, ProjectSecuritySettings? loadedPolicy = null)
    {
        this.sandboxMode = sandboxMode;
        this.disabledApplicationPlugins = new(ApplicationPluginFiles.Normalize(disabledApplicationPlugins), StringComparer.OrdinalIgnoreCase);
        // Use the same validated policy for plugin loading and all Lua callbacks of this session.
        policy = loadedPolicy ?? ProjectSecuritySettings.Load(directory);
        Api = new(directory, editor) { Engine = engine };
    }
    internal bool Manages(string source) => managedSources.Contains(source);
    internal bool IsDisabled(string source) => disabledApplicationPlugins.Contains(source);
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
    internal void Load(Func<IPluginContext> context, CancellationToken token = default,
        IEnumerable<string>? applicationPlugins = null, bool includeProjectPlugins = true)
        => PluginFailure.Invoke(Api.ProjectDirectory, "Загрузка плагинов", () =>
        {
            LoadCore(context, token, applicationPlugins, includeProjectPlugins);
            return true;
        });
    private void LoadCore(Func<IPluginContext> context, CancellationToken token,
        IEnumerable<string>? applicationPlugins, bool includeProjectPlugins)
    {
        if (!EngineLaunch.PluginsEnabled || !policy.AllowPlugins)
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
                    PluginPrivileges.EnsureUserProcess();
                    ApplicationPluginFiles.Validate(source);
                    if (BlockedBySandbox(source))
                        ApplicationLoads[source] = new(false, Blocked: true, Warning: "Для C# нужен доверенный режим.");
                    else
                    {
                        var declarations = PluginMetadata.ReadDeclarations(source);
                        LoadSource(source, source, context, declarations);
                        ApplicationLoads[source] = new(true, Warning: declarations.IsCompatible ? null :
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
        var manifests = Directory.EnumerateFiles(folder, "*.kneplugin.json").OrderBy(p => p, StringComparer.Ordinal).Take(65).ToArray();
        if (manifests.Length > 64) throw new InvalidDataException("Не более 64 расширений проекта.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (string path in manifests)
        {
            token.ThrowIfCancellationRequested(); PluginPrivileges.EnsureUserProcess();
            PluginFailure.Invoke(path, "Загрузка манифеста", () =>
            {
                PathSafety.EnsureInside(Api.ProjectDirectory, path);
                var manifest = PluginMetadata.ReadManifest(path);
                PluginApi.Id(manifest.Id);
                if (!ids.Add(manifest.Id)) throw new InvalidDataException("Повторный ID плагина: " + manifest.Id);
                string source = PathSafety.EnsureInside(Api.ProjectDirectory, VisualLua.ResolveTwin(PathSafety.ResolveRelative(Api.ProjectDirectory, manifest.Source)));
                if (!ScriptDocument.IsLuaPath(source) && !Path.GetExtension(source).Equals(".cs", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Расширение требует исходный .cs, .lua или .vlua до 8 МБ.");
                if (managedSources.Add(source) && !IsDisabled(source) && !BlockedBySandbox(source))
                    LoadSource(source, manifest.Source, context, PluginMetadata.ReadDeclarations(source, manifest));
                return true;
            });
        }
    }
    private bool BlockedBySandbox(string source) =>
        PluginSandbox.IsRestricted(sandboxMode) && Path.GetExtension(source).Equals(".cs", StringComparison.OrdinalIgnoreCase);

    private void LoadSource(string source, string diagnosticPath, Func<IPluginContext> context, PluginDeclarations declarations)
        => PluginFailure.Invoke(diagnosticPath, "Загрузка исходника", () =>
        {
            string previous = Api.SourcePath; Api.SourcePath = diagnosticPath;
            try { LoadSourceCore(source, diagnosticPath, context, declarations); return true; }
            finally { Api.SourcePath = previous; }
        });
    private void LoadSourceCore(string source, string diagnosticPath, Func<IPluginContext> context, PluginDeclarations declarations)
    {
        if (ScriptDocument.IsLuaPath(source))
        {
            string code = VisualLua.ReadProjectSource(source);
            if (PluginSandbox.IsRestricted(sandboxMode))
            {
                var sandbox = new LuaPluginSandbox(Api, source, PluginSandbox.LuaRights(sandboxMode!, declarations.Permissions));
                sandboxes.Add(sandbox);
                sandbox.Load(code, diagnosticPath);
            }
            else if (Api.Engine is LuaRuntime runtime) runtime.LoadLuaPluginManifest(diagnosticPath, code);
            else
            {
                editorLua ??= new NLua.Lua(); editorLua.State.Encoding = System.Text.Encoding.UTF8;
                new LuaPluginModule(Api, editorLua, policy.Restricted).Install(); LuaExecutionPolicy.Apply(editorLua, policy); editorLua.DoString(code, "@" + diagnosticPath);
            }
            return;
        }
        policy.DemandCSharp();
        var invocation = context();
        try { compiler.Execute(diagnosticPath, ScriptProtection.ReadText(source), invocation); }
        finally { (invocation as IDisposable)?.Dispose(); }
    }
    internal void Execute(string path, string source, IPluginContext context) => PluginFailure.Invoke(path, "Выполнение C#", () =>
    {
        if (PluginSandbox.IsRestricted(sandboxMode)) throw new InvalidOperationException("Для C# нужен доверенный режим.");
        policy.DemandCSharp();
        string previous = Api.SourcePath; Api.SourcePath = path;
        try { compiler.Execute(path, source, context); return true; }
        finally { Api.SourcePath = previous; }
    });
    public void Dispose()
    {
        Api.Dispose(); compiler.Dispose(); editorLua?.Dispose(); editorLua = null;
        foreach (var sandbox in sandboxes) sandbox.Dispose();
        sandboxes.Clear();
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
