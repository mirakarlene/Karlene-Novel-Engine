// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KNE.Player.Native;

// The allowlist is the same A-min and A-full revisions used by ReviewedGame. The worker
// verifies its own bytes and runs only those bytes, even if the files change.
internal sealed class GameProject : IStoryProgramSource
{
    private const string FullRevision = "5927832C282B1A67FF07B6727550AEB99709C12BFF14AF15E9C8E0EDE65ECEC6";
    internal bool Full { get; }
    internal byte[]? Tone { get; }
    private const string Revision = "F1C614C811E33651680B098AE1DE54A15A97703E4A6281473121B4FBF7AFF631";
    private readonly Dictionary<string, string> chunks = new(StringComparer.Ordinal);
    internal string Root { get; }
    internal RuntimeWindowSettings Window { get; }
    internal StoryProgram Program { get; }

    internal GameProject(string path)
    {
        Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var inventory = new List<string>();
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false, AttributesToSkip = 0, IgnoreInaccessible = false
        };
        int visited = 0;
        IEnumerable<FileSystemInfo> Enumerate(DirectoryInfo directory)
        {
            foreach (var entry in directory.EnumerateFileSystemInfos("*", options))
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) throw Unsupported();
                // Do not traverse saved data or count slots against the source limit.
                if (directory.FullName == Root && entry is DirectoryInfo &&
                    entry.Name.Equals("saves", StringComparison.OrdinalIgnoreCase)) continue;
                yield return entry;
                if (entry is DirectoryInfo child)
                    foreach (var nested in Enumerate(child)) yield return nested;
            }
        }
        foreach (var item in Enumerate(new DirectoryInfo(Root)))
        {
            if (++visited > 32) throw Unsupported();
            if (item is not FileInfo file) continue;
            var name = Path.GetRelativePath(Root, item.FullName).Replace('\\', '/');
            if (name == "log.txt") continue;
            using var input = file.OpenRead();
            if (input.Length > 2 * 1024 * 1024) throw Unsupported();
            var data = new byte[input.Length];
            input.ReadExactly(data);
            files.Add(name, data);
            inventory.Add($"{name} {Convert.ToHexString(SHA256.HashData(data))}\n");
        }
        inventory.Sort(StringComparer.Ordinal);
        string revision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(inventory))));
        if (revision is not (Revision or FullRevision)) throw Unsupported();
        Full = revision == FullRevision;

        var config = JsonSerializer.Deserialize<ProjectConfiguration>(files["project.json"], ProjectConfiguration.JsonOptions);
        if (config?.EntryPoints?.MainScene is not { } entry || config.EngineFormatVersion != 2) throw Unsupported();
        using var settings = JsonDocument.Parse(files["engine/window.json"]);
        var size = settings.RootElement;
        Window = new(config.DisplayName(Path.GetFileName(Root)), size.GetProperty("width").GetInt32(),
            size.GetProperty("height").GetInt32(), "#FF201134");
        using var game = JsonDocument.Parse(files["engine/game.json"]);
        if (!game.RootElement.GetProperty("main_menu").GetBoolean()) throw Unsupported();

        var startup = new List<(int Priority, string Name)>();
        foreach (var (name, bytes) in files)
        {
            if (Path.GetExtension(name) is not (".lua" or ".krl")) continue;
            var (priority, source) = LuaInitialization.Declaration(Encoding.UTF8.GetString(bytes));
            chunks.Add(name, source);
            if (priority != null || name == "game/scripts/gamelogic.lua") startup.Add((priority ?? 0, name));
        }
        var order = startup.OrderBy(s => s.Priority).ThenBy(s => s.Name, StringComparer.Ordinal).Select(s => s.Name).ToArray();
        List<StoryFunction> sceneFunctions = [new("main", entry, 1)];
        if (Full)
        {
            Tone = files["game/tone.wav"];
            const string chapter = "game/scenes/chapter.knegraph";
            var graph = GraphDocument.Parse(Encoding.UTF8.GetString(files[chapter]));
            chunks.Add(chapter, new ScriptCompiler().Compile(graph).Source);
            sceneFunctions.Add(new(graph.FunctionName, chapter, 2));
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

    private static InvalidDataException Unsupported() => new("Поддерживаются только контрольные проекты A-min и A-full без расширений.");
    public IEnumerable<string> OpeningScenes() => [Program.EntryPath];
    public string EntryFunction(string path, bool preMenu) => path == Program.EntryPath && !preMenu ? "main" : throw Unsupported();
    public string ChunkPath(string path) => path;
    public string SceneCode(string path) => chunks[path];
    public string PreMenuPath() => throw Unsupported();
    public string SubsystemCode(string path) => throw Unsupported();
    public FrameIdentity? ResolveFrame(string? file, int? line, string? node = null, int? functionLine = null, string? key = null) => null;
}
