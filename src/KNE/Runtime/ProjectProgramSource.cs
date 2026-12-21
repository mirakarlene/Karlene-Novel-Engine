// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace KNE;

/// <summary>Host inputs for a single revision. Inspecting reads declarations only, never runs init.</summary>
internal sealed class ProjectProgramSource(ProjectInfo project, EditorPreviewSource? editorSource, bool preview,
    bool pluginsEnabled, bool indexed) : IStoryProgramSource
{
    private IEnumerable<string>? IndexedFiles => indexed ? project.Files.Select(file => file.FilePath) : null;
    internal GameScripts? Catalog { get; private set; }
    private GameScripts Scripts => Catalog ??= GameScripts.Load(project, editorSource, pluginsEnabled, IndexedFiles, forExecution: true);
    private FrameCatalog? frames;
    private string EntryPath => preview ? Path.GetRelativePath(project.Path, project.MainScenePath) : Scripts.Main.Path;

    internal ProjectOpening Inspect() => new(EntryPath, Scripts.UsesFileSystem);

    internal StoryProgram Prepare(StartupTrace? trace = null)
    {
        using var phases = new StartupPhases(trace);
        phases.Begin("Диск · чтение и индексация сценариев");
        var scripts = Scripts;
        phases.Begin("Индексация фреймов");
        frames = FrameCatalog.ForExecution(project, scripts, editorSource);
        phases.Begin("Диск · чтение и хеширование файлов для сохранений");
        string fingerprint = ComputeFingerprint(scripts, IndexedFiles);
        string? debug = editorSource?.LuaDebug == true ? editorSource.RelativePath(project.Path) : null;
        string modules = Path.GetDirectoryName(project.InitScriptPath)!.Replace('\\', '/') + "/?.lua;" +
                         project.Path.Replace('\\', '/') + "/?.lua;";
        return new(scripts.Functions.Select(f => new StoryFunction(f.Name, f.Path, f.Line)).ToArray(),
            scripts.Initialization.Select(f => f.Path).ToArray(), EntryPath.Replace('\\', '/'), debug,
            modules, editorSource?.StepCommands == true, editorSource?.SceneTest == true, fingerprint, this);
    }

    public IEnumerable<string> OpeningScenes() => Scripts.OpeningScenePaths(project, preview);

    public string PreMenuPath() =>
        Path.GetRelativePath(project.Path, ProjectLifecycle.Resolve(project, project.Configuration.EntryPoints?.PreMenuScene)
            ?? throw new InvalidDataException("Сцена до главного меню не задана.")).Replace('\\', '/');

    public string EntryFunction(string path, bool preMenu)
    {
        // Keep validation after loading the entry chunk, including the original error order.
        string entryName = preMenu ? Scripts.PreviewFunction(path) :
            editorSource?.EntryFunction ?? (preview ? Scripts.PreviewFunction(path) : "main");
        if (editorSource?.EntryFunction != null && !Scripts.Functions.Any(f => f.Name == entryName &&
            f.Path.Equals(editorSource.RelativePath(project.Path), StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Функция предпросмотра не объявлена в выбранном файле: " + entryName);
        return entryName;
    }

    public FrameIdentity? ResolveFrame(string? file, int? line, string? node = null, int? functionLine = null, string? key = null)
    {
        if (file == null || line == null || frames == null) return null;
        return frames.ResolveKey(key, file, line.Value, functionLine) ?? frames.Resolve(file, line, node, functionLine);
    }

    /// <summary>Canonicalizes a project scene path for the coroutine scheduler's per-session cache.</summary>
    internal string ResolveScenePath(string relative)
    {
        string path = PathSafety.EnsureInside(project.Path, VisualLua.ResolveTwin(PathSafety.ResolveRelative(project.Path, relative)));
        if (!ScriptDocument.IsExecutablePath(path))
            throw new ArgumentException("Сцена должна быть Lua, Visual Lua, KRL или .knegraph.");
        if (!File.Exists(path)) throw new FileNotFoundException("Сцена не найдена: " + relative, path);
        return Path.GetRelativePath(project.Path, path).Replace('\\', '/').ToUpperInvariant();
    }

    public string ChunkPath(string path) => Scripts.FindFile(path).Path;

    public string SceneCode(string relative)
    {
        var script = Scripts.FindFile(relative);
        return Scripts.OutlineFor(script) != null ? Scripts.GraphSource(script, editorSource?.StepCommands == true) :
            frames!.Instrument(script.Path, script.Source);
    }

    // Public tooling can read a single file before a session has inspected the project.
    internal string ReadStandalone(string relative)
    {
        string path = PathSafety.ResolveRelative(project.Path, ResolveScenePath(relative));
        string code = VisualLua.ReadProjectSource(path);
        return ScriptDocument.IsVisualPath(path) ? VisualScript.Parse(code).Compile() : LuaSource.Prepare(code);
    }

    public string SubsystemCode(string relative)
    {
        string path = PathSafety.ResolveRelative(project.Path, relative);
        if (!ScriptDocument.IsVisualPath(path)) throw new InvalidDataException("Подсистема должна быть .knegraph.");
        var source = Scripts.FindFile(Path.GetRelativePath(project.Path, path));
        var graph = VisualScript.Parse(source.Source);
        string code = graph.Compile(editorPreview: editorSource?.StepCommands == true, subsystem: true);
        string declaration = "function " + graph.FunctionName + "()";
        int index = code.IndexOf(declaration, StringComparison.Ordinal);
        return code.Remove(index, declaration.Length).Insert(index, "return function()");
    }

    // Save validation must use a fresh disk scan even when startup used the worker index.
    internal string CurrentFingerprint() =>
        ComputeFingerprint(GameScripts.Load(project, null, pluginsEnabled, null, forExecution: true), null);

    private string ComputeFingerprint(GameScripts program, IEnumerable<string>? indexedFiles)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        string entry = preview ? program.PreviewFunction(Path.GetRelativePath(project.Path, project.MainScenePath)) : "main";
        hash.AppendData(Encoding.UTF8.GetBytes("functions-v1:" + entry));
        if (!pluginsEnabled) hash.AppendData(Encoding.UTF8.GetBytes("plugins-disabled"));
        // Include the resolved scene identity: previewing another scene must not accept its sibling's saves.
        hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(project.Path, project.MainScenePath)));
        // Initial worker load already indexed these paths. Restore still rescans
        // the project and reads current bytes to detect edits since the save.
        var files = indexedFiles ?? ProjectLoader.EnumerateFiles(project.Path, CancellationToken.None).Files;
        byte[] hashBuffer = new byte[65536];
        foreach (string relative in program.Files.Select(f => f.Path).Concat(files
                     .Where(path => Path.GetExtension(path).Equals(".cs", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".kneplugin.json", StringComparison.OrdinalIgnoreCase)).Select(path => Path.GetRelativePath(project.Path, path).Replace('\\', '/')))
                     .Append("project.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            string path = PathSafety.ResolveRelative(project.Path, relative);
            hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(project.Path, path)));
            ScriptProtection.AppendHash(path, hash, hashBuffer);
        }
        // Presentation changes should not invalidate a player's progress; initial game state should.
        foreach (var function in program.Functions.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.Name, StringComparer.Ordinal))
        {
            var settings = project.Engine.ScenePerformance.For(function.Path, function.Name);
            if (!settings.InitialState.EnumerateObject().Any() && settings.MaxCallDepth == null && settings.AllowTriggers) continue;
            hash.AppendData(Encoding.UTF8.GetBytes("scene-execution:" + function.Path + "::" + function.Name + ":" + settings.InitialState.GetRawText() + ":" + settings.MaxCallDepth + ":" + settings.AllowTriggers));
        }
        foreach (string path in pluginsEnabled ? project.ApplicationPlugins : [])
        {
            hash.AppendData(Encoding.UTF8.GetBytes("application-plugin:" + path));
            using var source = File.OpenRead(path);
            int read;
            while ((read = source.Read(hashBuffer)) != 0) hash.AppendData(hashBuffer.AsSpan(0, read));
        }
        string statePath = PathSafety.ResolveRelative(project.Path, "engine/state.json");
        if (File.Exists(statePath))
        {
            hash.AppendData(Encoding.UTF8.GetBytes("engine/state.json"));
            hash.AppendData(File.ReadAllBytes(statePath));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>Supplies project Lua modules with compiled or protected source in full-access mode.</summary>
    internal string[] PlayerModuleSource(string path, bool module)
    {
        if (module) path = path.Replace('.', '/') + ".lua";
        string besideInitializer = Path.GetRelativePath(project.Path, Path.Combine(Path.GetDirectoryName(project.InitScriptPath)!, path));
        bool encrypted = ScriptProtection.HasEmbeddedKey;
        string[] candidates = !module ? [path] : encrypted ? [path, besideInitializer] : [besideInitializer, path];
        foreach (string relative in candidates)
        {
            string full;
            try { full = PathSafety.EnsureInside(project.Path, VisualLua.ResolveTwin(Path.GetFullPath(relative, project.Path))); }
            catch (ArgumentException) { continue; }
            if (!File.Exists(full)) continue;
            if (encrypted || ScriptDocument.IsVisualLuaPath(full) ||
                ScriptDocument.IsLuaPath(relative) && !Path.GetExtension(relative).Equals(Path.GetExtension(full), StringComparison.OrdinalIgnoreCase))
                return [VisualLua.ReadProjectSource(full), full.Replace('\\', '/')];
            break;
        }
        return ["", ""];
    }

    /// <summary>Resolves a debug dependency inside the temporary project, including Visual Lua twins.</summary>
    internal string[] DebugModuleSource(string path, bool module)
    {
        string relative = module ? path.Replace('.', '/') + ".lua" : path;
        if (!ScriptDocument.IsLuaPath(relative)) throw new InvalidDataException("Зависимость должна иметь формат .lua или .vlua.");
        string? scriptsDirectory = module ? Path.GetDirectoryName(project.InitScriptPath) : null;
        var candidates = scriptsDirectory == null ? new[] { relative } : [Path.Combine(scriptsDirectory, relative), relative];
        foreach (string candidate in candidates)
        {
            string full = project.Engine.Security.ResolveFile(project.Path, candidate);
            full = PathSafety.EnsureInside(project.Path, VisualLua.ResolveTwin(full));
            if (!File.Exists(full)) continue;
            string name = Path.GetRelativePath(project.Path, full).Replace('\\', '/');
            string text = editorSource?.RelativePath(project.Path).Equals(name, StringComparison.OrdinalIgnoreCase) == true
                ? editorSource.Source : VisualLua.ReadProjectSource(full);
            return [LuaSource.Prepare(StartupScripts.Declaration(text).Source), name];
        }
        throw new FileNotFoundException("Модуль не найден во временной копии: " + path);
    }

    internal string[] ReadProjectEventForLua(string kind)
    {
        string? path = ProjectLifecycle.Resolve(project, ProjectLifecycle.Script(project.Configuration.EntryPoints, kind));
        if (path == null) return ["", ""];
        if (!ScriptDocument.IsCodePath(path) && !ScriptDocument.IsVisualLuaPath(path))
            throw new InvalidDataException("Событие проекта требует .lua, .vlua или .krl.");
        string relative = Path.GetRelativePath(project.Path, path).Replace('\\', '/');
        return [LuaSource.Prepare(StartupScripts.Declaration(VisualLua.ReadProjectSource(path)).Source), relative];
    }
}
