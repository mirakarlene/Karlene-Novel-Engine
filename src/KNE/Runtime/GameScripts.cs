// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;

namespace KNE;

/// <summary>A read-only catalog of project functions and the single game entry point.</summary>
public sealed class GameScripts
{
    private readonly Dictionary<string, GameScript> filesByPath;
    // The public editor catalog retains editable documents. Session catalogs retain
    // only source and compact navigation/identity data after structural validation.
    internal readonly record struct Block(string Id, ScriptNodeKind Kind, string Target);
    internal sealed record Outline(string Function, Block[] Blocks);
    private readonly Dictionary<string, Outline> outlines;
    internal Outline? OutlineFor(GameScript file) => outlines.GetValueOrDefault(file.Path);
    internal VisualScript? GraphFor(GameScript file) => file.Graph ??
        (outlines.ContainsKey(file.Path) ? VisualScript.Parse(file.Source) : null);
    internal int CompiledGraphCount => graphSources.Count;
    private readonly Dictionary<(string Path, bool StepCommands), (string Source, IReadOnlyDictionary<string, int>? Lines)> graphSources = new();
    public IReadOnlyList<GameScript> Files { get; }
    public IReadOnlyList<GameFunction> Functions { get; }
    public GameFunction Main { get; }
    public IReadOnlyList<GameScript> Initialization { get; }
    internal bool UsesFileSystem { get; }

    private GameScripts(List<GameScript> files, List<GameFunction> functions, GameFunction main, bool usesFileSystem,
        Dictionary<string, Outline> outlines)
    {
        this.outlines = outlines;
        Files = files; Functions = functions; Main = main;
        filesByPath = files.ToDictionary(file => file.Path, StringComparer.OrdinalIgnoreCase);
        Initialization = files.Where(f => f.Priority != null).OrderBy(f => f.Priority).ThenBy(f => f.Path, StringComparer.Ordinal).ToArray();
        UsesFileSystem = usesFileSystem;
    }

    /// <summary>Validates all declarations before any project code runs; main must be globally unique.</summary>
    public static GameScripts Load(ProjectInfo project, EditorPreviewSource? editorSource = null, bool pluginsEnabled = true) =>
        Load(project, editorSource, pluginsEnabled, null);

    internal static GameScripts Load(ProjectInfo project, EditorPreviewSource? editorSource, bool pluginsEnabled,
        IEnumerable<string>? loadedFiles, bool forExecution = false)
    {
        var inputs = new ScriptCatalogInputs(project, editorSource, pluginsEnabled, loadedFiles);
        var outlines = new Dictionary<string, Outline>(StringComparer.OrdinalIgnoreCase);
        var files = new List<GameScript>(); var functions = new List<GameFunction>();
        bool usesFileSystem = false;
        foreach (string candidate in inputs.Paths)
        {
            string full = PathSafety.EnsureInside(project.Path, candidate);
            string path = Path.GetRelativePath(project.Path, full).Replace('\\', '/');
            string source = "";
            try
            {
                source = inputs.Read(full, path, out bool overridden);
                if (ScriptDocument.IsVisualPath(full) && !overridden)
                {
                    var graph = VisualScript.Parse(source);
                    if (forExecution)
                        outlines.Add(path, new(graph.FunctionName, graph.Nodes.Select(n => new Block(n.Id, n.Kind,
                            n.Kind is ScriptNodeKind.GotoScene or ScriptNodeKind.CallScene or ScriptNodeKind.ConditionalGoto or ScriptNodeKind.Subsystem
                                ? n.Path : "")).ToArray()));
                    files.Add(new(path, source, graph.InitPriority, forExecution ? null : graph));
                    functions.Add(new(graph.FunctionName, path, 1));
                    usesFileSystem |= graph.Nodes.Any(node => node.Kind is >= ScriptNodeKind.FileRead and <= ScriptNodeKind.FreezeScan);
                }
                else
                {
                    if (inputs.IsExtension(full))
                    {
                        files.Add(new(path, source, null, null));
                        usesFileSystem |= LuaSource.UsesFileSystem(source);
                        continue;
                    }
                    var declaration = StartupScripts.Declaration(source);
                    var opening = LuaSource.InspectOpening(declaration.Source);
                    files.Add(new(path, opening.Executable, declaration.Priority ?? (full.Equals(project.InitScriptPath, StringComparison.OrdinalIgnoreCase) ? 0 : null), null));
                    functions.AddRange(opening.Functions.Select(f => new GameFunction(f.Name, path, f.Line)));
                    usesFileSystem |= opening.UsesFiles;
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
        return new(files, functions, mains[0], usesFileSystem, outlines);
    }

    public GameScript FindFile(string path)
    {
        string normalized = path.Replace('\\', '/');
        if (filesByPath.TryGetValue(normalized, out var file)) return file;
        if (ScriptDocument.IsLuaPath(normalized) && filesByPath.TryGetValue(Path.ChangeExtension(normalized,
            ScriptDocument.IsVisualLuaPath(normalized) ? ".lua" : ".vlua"), out var twin)) return twin;
        throw new FileNotFoundException("Сценарий не найден в проекте: " + path);
    }

    // An explicit integrity scan checks every scene. Reuse an existing chunk but
    // do not populate the session cache with all the unvisited scenes it scans.
    internal string DiagnosticCode(GameScript script, VisualScript graph) =>
        graphSources.TryGetValue((script.Path, false), out var cached) ? cached.Source :
        SceneCompilationCache.Read(script) ?? graph.CompileScene().Source;

    internal string GraphSource(GameScript script, bool stepCommands) => GraphCode(script, stepCommands).Source;

    // A cached player artifact contains Lua only. Freshly compiled scenes carry their
    // own marker positions, keyed by the same revision and stepping mode as the code.
    internal (string Source, IReadOnlyDictionary<string, int>? Lines) GraphCode(GameScript script, bool stepCommands)
    {
        var key = (script.Path, stepCommands);
        if (graphSources.TryGetValue(key, out var cached)) return cached;
        if (!stepCommands && SceneCompilationCache.Read(script) is { } source)
            return graphSources[key] = (source, null);

        var result = GraphFor(script)!.CompileScene(stepCommands);
        return graphSources[key] = (result.Source, result.NodeLines);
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
        IEnumerable<string?> GraphTargets(IEnumerable<Block> nodes) =>
            nodes.Where(node => node.Kind is ScriptNodeKind.GotoScene or ScriptNodeKind.CallScene or ScriptNodeKind.ConditionalGoto or ScriptNodeKind.Subsystem)
                .Select(node => node.Kind == ScriptNodeKind.Subsystem ? node.Target.Replace('\\', '/') : byName.GetValueOrDefault(node.Target));
        var pending = new Queue<string>(seen);
        int remaining = project.Engine.Performance.PreloadScenes;
        while (remaining > 0 && pending.TryDequeue(out var current))
        {
            var script = FindFile(current);
            IEnumerable<string?> targets = OutlineFor(script) is { } outline
                ? GraphTargets(outline.Blocks)
                : script.Graph is { } graph
                ? GraphTargets(graph.Nodes.Select(n => new Block(n.Id, n.Kind, n.Path)))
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
