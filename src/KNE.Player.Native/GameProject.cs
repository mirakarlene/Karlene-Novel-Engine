// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KNE.Player.Native;

internal sealed record PreviewDraft(string File, string Source, int Line, string? NodeId, string? Function, bool Scene, bool InTab=false, bool WaitForEditor=false);

// Both processes independently admit a snapshot. Only the exact A-min, A-full and
// A-restart controls can bypass the restricted grammar for their Lua services.
internal sealed partial class GameProject : IStoryProgramSource
{
    private const string FullRevision = "5927832C282B1A67FF07B6727550AEB99709C12BFF14AF15E9C8E0EDE65ECEC6";
    private const string RestartRevision = "68982C225B817897DCAE87BB8F4F99034B22BA343EDB8DECDC9F3DB882E92341";
    internal int Depth { get; }
    internal JsonElement Game { get; }
    internal ScreenLayouts Layouts { get; } = ScreenLayouts.Defaults();
    internal ProjectConfiguration Configuration { get; }
    internal bool Full { get; }
    private const string Revision = "F1C614C811E33651680B098AE1DE54A15A97703E4A6281473121B4FBF7AFF631";
    private readonly Dictionary<string, string> chunks = new(StringComparer.Ordinal);
    internal string Root { get; }
    internal string Language { get; }
    internal RuntimeWindowSettings Window { get; }
    internal StoryProgram Program { get; }

    internal string SaveIdentity => Installation.Manifest is { } game ? "kne-game:" + game.GameId : Root;

    internal PreviewDraft? Draft { get; }
    private readonly string entryFunction = "main";

    internal GameProject(string path, PreviewDraft? draft = null)
    {
        Draft = draft;
        if (draft != null && (Installation.Manifest != null || draft.Source == null || draft.File == null ||
            Path.GetExtension(draft.File) is not (".knegraph" or ".krl") || draft.Line < 1))
            throw Unsupported("Для предпросмотра нужен сценарий KRL или блок-схема .knegraph.");
        Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var inventory = new List<string>();
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false, AttributesToSkip = 0, IgnoreInaccessible = false
        };
        int visited = 0;
        long total = 0;
        IEnumerable<FileSystemInfo> Enumerate(DirectoryInfo directory)
        {
            foreach (var entry in directory.EnumerateFileSystemInfos("*", options))
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException($"Ссылка в проекте «{entry.Name}» недопустима.");
                // Do not traverse saved data or count slots against the source limit.
                if (directory.FullName == Root && entry is DirectoryInfo &&
                    (entry.Name.Equals("saves", StringComparison.OrdinalIgnoreCase) ||
                     entry.Name.Equals("data", StringComparison.OrdinalIgnoreCase))) continue;
                yield return entry;
                if (entry is DirectoryInfo child)
                    foreach (var nested in Enumerate(child)) yield return nested;
            }
        }
        foreach (var item in Enumerate(new DirectoryInfo(Root)))
        {
            if (++visited > 2048) throw Unsupported("В проекте больше 2048 файлов и папок.");
            if (item is not FileInfo file) continue;
            var name = Path.GetRelativePath(Root, item.FullName).Replace('\\', '/');
            if (name is "log.txt" or "engine/build.json") continue;
            if (IsMedia(name))
            {
                Media.Add(name);
                if (name != "game/tone.wav") { inventory.Add($"media {name}\n"); continue; }
            }
            using var input = file.OpenRead();
            bool packagedScript = Installation.Manifest != null && ScriptProtection.IsScript(name);
            if (input.Length > 8 * 1024 * 1024 + (packagedScript ? 36 : 0)) throw Unsupported($"«{name}» превышает лимит 8 МиБ.");
            var data = new byte[input.Length];
            input.ReadExactly(data);
            if (packagedScript) data = ScriptProtection.Decode(data);
            // Replace one existing file in memory before validation and hashing.
            // No temporary script, slot or cache is written to the project.
            if (draft?.File == name)
            {
                data = Encoding.UTF8.GetBytes(draft.Source);
                if (data.Length > 8 * 1024 * 1024) throw Unsupported($"Черновик «{name}» превышает лимит 8 МиБ.");
            }
            if ((total += data.Length) > 64 * 1024 * 1024) throw Unsupported("Превышен лимит 64 МиБ для загружаемых данных проекта.");
            files.Add(name, data);
            inventory.Add($"{name} {Convert.ToHexString(SHA256.HashData(data))}\n");
        }
        inventory.Sort(StringComparer.Ordinal);
        string revision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(inventory))));
        RevisionId = revision;
        Full = revision != Revision;

        byte[] Required(string file) => files.TryGetValue(file, out var bytes)
            ? bytes : throw new InvalidDataException($"Отсутствует обязательный файл «{file}».");
        var config = JsonSerializer.Deserialize<ProjectConfiguration>(Required("project.json"), ProjectConfiguration.JsonOptions);
        if (config?.EntryPoints?.MainScene is not { } entry) throw new InvalidDataException("В project.json не задана основная сцена.");
        if (config.EngineFormatVersion != 2) throw Unsupported("В project.json требуется kne_format_version 2.");
        Configuration = config;
        Language = config.Metadata?.DefaultLanguage ?? "ru";
        var hooks = config.EntryPoints;
        var hook = new[] { hooks.PreMenuScene, hooks.SplashImage, hooks.IdleScript, hooks.SaveScript,
            hooks.ExitScript, hooks.MenuScript, hooks.ErrorScript }.FirstOrDefault(h => !string.IsNullOrWhiteSpace(h));
        if (hook != null) throw Unsupported($"project.json — дополнительная точка входа «{hook}» пока не поддерживается.");
        if (!string.IsNullOrWhiteSpace(hooks.InitScript) && (hooks.InitScript != "game/scripts/gamelogic.lua" ||
            !files.ContainsKey(hooks.InitScript))) throw Unsupported("project.json — для инициализации поддерживается только game/scripts/gamelogic.lua.");
        using var settings = JsonDocument.Parse(Required("engine/window.json"));
        var size = settings.RootElement;
        Window = new(config.DisplayName(Path.GetFileName(Root)), size.GetProperty("width").GetInt32(),
            size.GetProperty("height").GetInt32(), "#FF201134");
        using var game = JsonDocument.Parse(Required("engine/game.json"));
        Game = game.RootElement.Clone();
        // Previews start at the requested function and never open the main
        // menu. Keep the menu requirement for normal and exported games.
        if (draft == null && !Game.GetProperty("main_menu").GetBoolean()) throw Unsupported("В engine/game.json отключено главное меню.");
        Depth = Game.TryGetProperty("rollback_depth", out var depth) ? depth.GetInt32() : 100;
        if (Depth is < 0 or > 1000) throw Unsupported("В engine/game.json глубина отката должна быть от 0 до 1000.");

        if (Window.Width is < 320 or > 8192 || Window.Height is < 180 or > 8192)
            throw Unsupported("В engine/window.json требуется размер окна от 320×180 до 8192×8192.");
        if (Game.TryGetProperty("auto_save_actions", out var count) && count.GetInt32() is < 1 or > 1000)
            throw Unsupported("В engine/game.json задайте auto_save_actions от 1 до 1000.");
        SeparateModules(files);
        ReadSettings(files);
        var startup = new List<(int Priority, string Name)>();
        foreach (var (name, bytes) in files)
        {
            var extension = Path.GetExtension(name);
            if (extension.ToLowerInvariant() is ".lua" or ".krl" or ".knegraph" &&
                (!name.StartsWith("game/", StringComparison.Ordinal) || extension != extension.ToLowerInvariant()))
                throw Unsupported($"«{name}» — поместите сценарий в game и укажите расширение строчными буквами.");
            if (extension is not (".lua" or ".krl")) continue;
            if (revision is not (Revision or FullRevision or RestartRevision))
                CheckSource(name, new UTF8Encoding(false, true).GetString(bytes));
            var (priority, source) = LuaInitialization.Declaration(Encoding.UTF8.GetString(bytes));
            chunks.Add(name, source);
            if (priority != null || name == "game/scripts/gamelogic.lua") startup.Add((priority ?? 0, name));
        }
        var order = startup.OrderBy(s => s.Priority).ThenBy(s => s.Name, StringComparer.Ordinal).Select(s => s.Name).ToArray();
        List<StoryFunction> sceneFunctions = [];
        foreach (var (name, source) in chunks)
            if (name.EndsWith(".krl", StringComparison.Ordinal))
                sceneFunctions.AddRange(LuaSource.Functions(source).Select(f => new StoryFunction(f.Name, name, f.Line)));
        foreach (var (name, bytes) in files.Where(p => p.Key.EndsWith(".knegraph", StringComparison.Ordinal)))
        {
            var graph = GraphDocument.Parse(Encoding.UTF8.GetString(bytes));
            CheckGraph(name, graph);
            chunks.Add(name, new ScriptCompiler().Compile(graph, editorPreview: draft is { Scene: false }).Source);
            sceneFunctions.Add(new(graph.FunctionName, name, 1));
        }
        if (!sceneFunctions.Any(f => f.Path == entry && f.Name == "main") ||
            sceneFunctions.DistinctBy(f => f.Name).Count() != sceneFunctions.Count)
            throw new InvalidDataException($"Проверьте функцию main в «{entry}» и уникальность имён функций.");
        if (draft != null)
        {
            entry = draft.File;
            entryFunction = draft.Function ?? "main";
            if (!sceneFunctions.Any(f => f.Path == entry && f.Name == entryFunction)) throw new InvalidDataException($"В «{entry}» не найдена функция «{entryFunction}».");
        }
        Program = new(sceneFunctions, order, entry, null, "", false, false, Fingerprint(), this);

        // Match ProjectProgramSource for projects without extensions or scene overrides.
        // Hash the admitted bytes, never a later revision reopened by the worker.
        string Fingerprint()
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            void Append(string value) => hash.AppendData(Encoding.UTF8.GetBytes(value));
            Append("functions-v1:main");
            Append(entry.Replace('/', Path.DirectorySeparatorChar));
            foreach (string name in chunks.Keys.Append("project.json").Order(StringComparer.OrdinalIgnoreCase))
            {
                Append(name.Replace('/', Path.DirectorySeparatorChar));
                hash.AppendData(files[name]);
            }
            if (files.TryGetValue("engine/state.json", out var state))
            {
                Append("engine/state.json");
                hash.AppendData(state);
            }
            return Convert.ToHexString(hash.GetHashAndReset());
        }
    }

    private static UnsupportedProjectException Unsupported(string reason) => new(reason);
    public IEnumerable<string> OpeningScenes() => [Program.EntryPath];
    public string EntryFunction(string path, bool preMenu) => path == Program.EntryPath && !preMenu ? entryFunction : throw Unsupported($"Не поддерживается точка входа «{path}».");
    public string ChunkPath(string path) => path;
    public string SceneCode(string path) => chunks[path];
    public string PreMenuPath() => throw Unsupported("Сцена перед меню пока не поддерживается.");
    public string SubsystemCode(string path) => throw Unsupported($"Подсистема «{path}» пока не поддерживается.");
    public FrameIdentity? ResolveFrame(string? file, int? line, string? node = null, int? functionLine = null, string? key = null) => null;
}
