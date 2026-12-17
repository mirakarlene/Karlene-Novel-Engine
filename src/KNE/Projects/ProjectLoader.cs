// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.ObjectModel;
using System.IO;
using System.IO.Enumeration;
using System.Text.Json;

namespace KNE;

/// <summary>A loaded project and its resolved entry points.</summary>
public sealed class ProjectInfo
{
    public required string Path { get; init; }
    public required ProjectConfiguration Configuration { get; init; }
    public string Name => Configuration.DisplayName(System.IO.Path.GetFileName(Path));
    public string Title => string.IsNullOrWhiteSpace(Configuration.GameInfo?.Title) ? Name : Configuration.GameInfo.Title;
    internal string CreationName => !string.IsNullOrWhiteSpace(Configuration.Metadata?.CreationName)
        ? Configuration.Metadata.CreationName
        : System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(Path));
    public ObservableCollection<ProjectFile> Files { get; } = [];
    /// <summary>Project directories, including empty ones, excluding ignored paths and symbolic links.</summary>
    public IReadOnlyList<string> Directories { get; internal set; } = [];
    public List<string> Warnings { get; } = [];
    public EngineSettings Engine { get; init; } = new();
    /// <summary>User-selected application extensions for this session; never persisted into project.json.</summary>
    public IReadOnlyList<string> ApplicationPlugins { get; internal set; } = [];
    internal string? PluginSandboxMode { get; set; }
    internal IReadOnlyList<string> DisabledApplicationPlugins { get; set; } = [];

    public string MainScenePath => ResolveEntry(Configuration.EntryPoints?.MainScene, ["game/scenes/main.krl", "main.krl"], ".krl");
    public string InitScriptPath => ResolveEntry(Configuration.EntryPoints?.InitScript, ["game/scripts/gamelogic.lua", "game/scripts/game_init.lua", "gamelogic.lua"], null);

    private string ResolveEntry(string? configured, string[] defaults, string? extension)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            string declaredPath = PathSafety.EnsureInside(Path, VisualLua.ResolveTwin(PathSafety.ResolveRelative(Path, configured)));
            if (File.Exists(declaredPath)) return declaredPath;
            // Older KNE templates declared game_init.lua but created gamelogic.lua.
            if (configured.Replace('\\', '/') == "game/scripts/game_init.lua")
            {
                string legacyPath = PathSafety.ResolveRelative(Path, "game/scripts/gamelogic.lua");
                if (File.Exists(legacyPath)) return legacyPath;
            }
            throw new FileNotFoundException("Не найден файл, указанный в entry_points: " + configured, declaredPath);
        }
        foreach (string candidate in defaults)
        {
            string fullPath = PathSafety.EnsureInside(Path, VisualLua.ResolveTwin(PathSafety.ResolveRelative(Path, candidate)));
            if (File.Exists(fullPath)) return fullPath;
        }
        if (extension != null)
        {
            var candidates = Files.Where(f => System.IO.Path.GetExtension(f.FilePath).Equals(extension, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (candidates.Length == 1 && File.Exists(candidates[0].FilePath))
                return PathSafety.EnsureInside(Path, candidates[0].FilePath);
        }
        throw new FileNotFoundException("Укажите существующий файл в entry_points: " + (extension == null ? "init_script" : "main_scene"));
    }
}

public static class ProjectLoader
{
    private static readonly EnumerationOptions FileListingOptions = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = false
    };
    public static Task<ProjectInfo> LoadProjectAsync(string projectPath, CancellationToken cancellationToken = default) =>
        LoadProjectAsync(projectPath, cancellationToken, null);

    internal static async Task<ProjectInfo> LoadProjectAsync(string projectPath, CancellationToken cancellationToken, StartupTrace? trace)
    {
        string root = PathSafety.NormalizeDirectory(projectPath);
        PathSafety.RejectLinks(root);
        string configPath = PathSafety.ResolveRelative(root, "project.json");
        string json;
        using (trace?.Stage("Диск · чтение project.json"))
            json = await File.ReadAllTextAsync(configPath, cancellationToken);
        ProjectConfiguration configuration;
        try
        {
            configuration = JsonSerializer.Deserialize<ProjectConfiguration>(json, ProjectConfiguration.JsonOptions)
                ?? throw new InvalidDataException("project.json не должен содержать null.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Некорректный project.json: " + ex.Message, ex);
        }

        ProjectCompatibility.CheckEngineVersion(configuration);
        bool hasEngine = File.Exists(PathSafety.ResolveRelative(root, "engine/window.json")) ||
            File.Exists(PathSafety.ResolveRelative(root, "engine/screens.json")) ||
            File.Exists(PathSafety.ResolveRelative(root, "engine/theme.json")) ||
            File.Exists(PathSafety.ResolveRelative(root, "engine/game.json")) ||
            File.Exists(PathSafety.ResolveRelative(root, "engine/state.json"));
        EngineSettings engine;
        using (trace?.Stage("Диск · загрузка engine/*.json"))
            engine = hasEngine ? EngineSettings.Load(root) : new EngineSettings
            {
                Window = new WindowDefaults { Width = 800, Height = 600 },
                Theme = new GameTheme { BackgroundColor = "#FF2D2D30", Pattern = false },
                Game = new GameDefaults { MainMenu = false }, Security = ProjectSecuritySettings.Load(root),
                Performance = PerformanceSettingsStore.LoadProject(root), ScenePerformance = PerformanceSettingsStore.LoadScenes(root)
            };
        var result = new ProjectInfo { Path = root, Configuration = configuration, Engine = engine };
        (List<string> Files, List<string> Directories, List<string> Warnings) snapshot;
        using (trace?.Stage("Диск · обход каталогов проекта"))
            snapshot = await Task.Run(() => EnumerateFiles(root, cancellationToken, engine.Performance), cancellationToken);
        foreach (string file in snapshot.Files) result.Files.Add(new ProjectFile { FilePath = file });
        result.Directories = snapshot.Directories;
        result.Warnings.AddRange(snapshot.Warnings);
        return result;
    }

    internal static (List<string> Files, List<string> Directories, List<string> Warnings) EnumerateFiles(string root, CancellationToken cancellationToken,
        ProjectPerformanceSettings? performance = null)
    {
        var files = new List<string>();
        var directories = new List<string>();
        var warnings = new List<string>();
        var pending = new Stack<string>();
        string savesDirectory = (performance ?? PerformanceSettingsStore.LoadProject(root)).ResolveSavesPath(root);
        string luaLayouts = Path.Combine(root, VisualLua.LayoutDirectory);
        pending.Push(root);
        while (pending.TryPop(out string? directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Windows supplies attributes in the directory listing. Avoid a
            // separate filesystem call for every texture, audio file and script.
            var entries = new FileSystemEnumerable<(string Path, FileAttributes Attributes)>(directory,
                static (ref FileSystemEntry entry) => (entry.ToFullPath(), entry.Attributes), FileListingOptions);
            foreach (var (entry, attributes) in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (entry.Equals(savesDirectory, StringComparison.OrdinalIgnoreCase) ||
                    entry.Equals(luaLayouts, StringComparison.OrdinalIgnoreCase)) continue;
                if (directory.Equals(root, StringComparison.OrdinalIgnoreCase) &&
                    (Path.GetFileName(entry).Equals("saves", StringComparison.OrdinalIgnoreCase) ||
                     Path.GetFileName(entry).Equals(".kne-backups", StringComparison.OrdinalIgnoreCase))) continue;
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    warnings.Add("Пропущена символическая ссылка: " + entry);
                    continue;
                }
                if ((attributes & FileAttributes.Directory) != 0) { directories.Add(entry); pending.Push(entry); }
                else files.Add(entry);
            }
        }
        files.Sort(StringComparer.OrdinalIgnoreCase);
        directories.Sort(StringComparer.OrdinalIgnoreCase);
        return (files, directories, warnings);
    }
}
