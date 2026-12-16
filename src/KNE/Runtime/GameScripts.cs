// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;

namespace KNE;

/// <summary>A read-only catalog of project functions and the single game entry point.</summary>
public sealed class GameScripts
{
    private readonly Dictionary<string, GameScript> filesByPath;
    private readonly Dictionary<(string Path, bool StepCommands), string> graphSources = new();
    public IReadOnlyList<GameScript> Files { get; }
    public IReadOnlyList<GameFunction> Functions { get; }
    public GameFunction Main { get; }
    public IReadOnlyList<GameScript> Initialization { get; }

    private GameScripts(List<GameScript> files, List<GameFunction> functions, GameFunction main)
    {
        Files = files; Functions = functions; Main = main;
        filesByPath = files.ToDictionary(file => file.Path, StringComparer.OrdinalIgnoreCase);
        Initialization = files.Where(f => f.Priority != null).OrderBy(f => f.Priority).ThenBy(f => f.Path, StringComparer.Ordinal).ToArray();
    }

    /// <summary>Validates all declarations before any project code runs; main must be globally unique.</summary>
    public static GameScripts Load(ProjectInfo project, EditorPreviewSource? editorSource = null, bool pluginsEnabled = true) =>
        Load(project, editorSource, pluginsEnabled, null);

    internal static GameScripts Load(ProjectInfo project, EditorPreviewSource? editorSource, bool pluginsEnabled,
        IEnumerable<string>? loadedFiles)
    {
        pluginsEnabled = pluginsEnabled && project.Engine.Security.AllowPlugins;
        string init = project.InitScriptPath;
        var extensionSources = pluginsEnabled ? PluginHost.ManifestSourcePaths(project.Path) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var applicationSources = ApplicationPluginFiles.Normalize(project.ApplicationPlugins).ToHashSet(StringComparer.OrdinalIgnoreCase);
        extensionSources.UnionWith(applicationSources);
        string? draftPath = editorSource?.RelativePath(project.Path);
        var paths = (loadedFiles ?? ProjectLoader.EnumerateFiles(project.Path, CancellationToken.None).Files)
            .Where(ScriptDocument.IsExecutablePath)
            .Where(p => pluginsEnabled || !EngineLaunch.IsPluginPath(Path.GetRelativePath(project.Path, p)) && !applicationSources.Contains(p))
            .Append(init).Append(project.MainScenePath).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => Path.GetRelativePath(project.Path, p), StringComparer.Ordinal);
        var files = new List<GameScript>(); var functions = new List<GameFunction>();
        foreach (string candidate in paths)
        {
            string full = PathSafety.EnsureInside(project.Path, candidate);
            string path = Path.GetRelativePath(project.Path, full).Replace('\\', '/');
            string source = "";
            try
            {
                bool overridden = path.Equals(draftPath, StringComparison.OrdinalIgnoreCase);
                source = overridden ? editorSource!.Source : VisualLua.ReadProjectSource(full);
                if (ScriptDocument.IsVisualPath(full) && !overridden)
                {
                    var graph = VisualScript.Parse(source);
                    files.Add(new(path, source, graph.InitPriority, graph));
                    functions.Add(new(graph.FunctionName, path, 1));
                }
                else
                {
                    if (extensionSources.Contains(full)) { files.Add(new(path, source, null, null)); continue; }
                    var declaration = StartupScripts.Declaration(source);
                    files.Add(new(path, LuaSource.Prepare(declaration.Source), declaration.Priority ?? (full.Equals(init, StringComparison.OrdinalIgnoreCase) ? 0 : null), null));
                    functions.AddRange(LuaSource.Functions(source).Select(f => new GameFunction(f.Name, path, f.Line)));
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                int? line = ex.InnerException is System.Text.Json.JsonException { LineNumber: { } jsonLine } ? checked((int)jsonLine + 1) :
                    ScriptDocument.IsCodePath(full) && ex is InvalidDataException ? LuaSource.FirstExecutableLine(source) : null;
                GameErrorReport.Attach(ex, GameErrorReport.Create(project, ex, "Проверка сценариев") with { File = path, Line = line });
                throw;
            }
        }
        var mains = functions.Where(f => f.Name == "main").ToArray();
        if (mains.Length != 1)
            throw new InvalidDataException(mains.Length == 0 ? "Ошибка запуска: в проекте нужна одна функция main(). Ни одного объявления не найдено." :
                "Ошибка запуска: функция main() должна быть одна. Найдено: " + mains.Length + ".\n" +
                string.Join("\n", mains.Select(f => f.Path + ":" + f.Line)));
        return new(files, functions, mains[0]);
    }

    public GameScript FindFile(string path)
    {
        string normalized = path.Replace('\\', '/');
        if (filesByPath.TryGetValue(normalized, out var file)) return file;
        if (ScriptDocument.IsLuaPath(normalized) && filesByPath.TryGetValue(Path.ChangeExtension(normalized,
            ScriptDocument.IsVisualLuaPath(normalized) ? ".lua" : ".vlua"), out var twin)) return twin;
        throw new FileNotFoundException("Сценарий не найден в проекте: " + path);
    }

    internal static bool UsesFileSystem(GameScript script)
    {
        if (script.Graph is { } graph)
            return graph.Nodes.Any(node => node.Kind is >= ScriptNodeKind.FileRead and <= ScriptNodeKind.FreezeScan);
        return LuaSyntax.Parse(script.Source).Any(token => token.Kind is LuaTokenKind.Function or LuaTokenKind.Identifier &&
            SystemBlocks.UsesFileSystem(script.Source[token.Start..token.End]));
    }

    internal string GraphSource(GameScript script, bool stepCommands)
    {
        var key = (script.Path, stepCommands);
        if (!graphSources.TryGetValue(key, out string? source))
            graphSources[key] = source = (!stepCommands ? SceneCompilationCache.Read(script) : null) ??
                script.Graph!.Compile(editorPreview: stepCommands);
        return source;
    }

    internal IEnumerable<string> OpeningScenePaths(ProjectInfo project, bool preview)
    {
        string entry = preview ? Path.GetRelativePath(project.Path, project.MainScenePath).Replace('\\', '/') : Main.Path;
        yield return entry;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { entry };
        if (!preview && project.Configuration.EntryPoints?.PreMenuScene is { Length: > 0 } preMenu)
        {
            string path = preMenu.Replace('\\', '/');
            if (filesByPath.ContainsKey(path) && seen.Add(path)) yield return path;
        }
        if (!project.Engine.Performance.Preloading) yield break;

        var byName = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var function in Functions) byName.TryAdd(function.Name, function.Path);
        var pending = new Queue<string>(seen);
        int remaining = project.Engine.Performance.PreloadScenes;
        while (remaining > 0 && pending.TryDequeue(out var current))
        {
            var script = FindFile(current);
            IEnumerable<string?> targets = script.Graph is { } graph
                ? graph.Nodes.Where(node => node.Kind is ScriptNodeKind.GotoScene or ScriptNodeKind.CallScene or ScriptNodeKind.ConditionalGoto or ScriptNodeKind.Subsystem)
                    .Select(node => node.Kind == ScriptNodeKind.Subsystem ? node.Path.Replace('\\', '/') : byName.GetValueOrDefault(node.Path))
                : SceneNavigationSource.Read(script.Source, LuaSource.Functions(script.Source)).References
                    .Select(reference => reference.Path ? reference.Target.Replace('\\', '/') : byName.GetValueOrDefault(reference.Target));
            foreach (string? target in targets)
            {
                if (target == null || !filesByPath.ContainsKey(target) || !seen.Add(target)) continue;
                yield return target;
                pending.Enqueue(target);
                if (--remaining == 0) break;
            }
        }
    }

    public string PreviewFunction(string path)
    {
        var names = Functions.Where(f => f.Path.Equals(path.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)).ToArray();
        if (names.Any(f => f.Name == "main")) return "main";
        if (names.Length == 1) return names[0].Name;
        throw new InvalidDataException("Для предпросмотра файл должен содержать одну именованную игровую функцию или main().");
    }
}

public sealed record GameFunction(string Name, string Path, int Line);
public sealed record GameScript(string Path, string Source, int? Priority, VisualScript? Graph)
{
    public string ExecutableSource => Graph?.Compile() ?? Source;
}
