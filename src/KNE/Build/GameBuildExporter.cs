// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;

namespace KNE;

/// <summary>A completed, owned output folder and its launchable Windows x64 executable.</summary>
public sealed record GameBuildResult(string Directory, string Executable, string? Package);

/// <summary>Publishes the shared player using the installed .NET 11 SDK; stages outputs without replacing user files.</summary>
public sealed class GameBuildExporter
{
    private readonly Func<Stream> openSource;

    public GameBuildExporter() : this(() => HostBinary.Assembly.GetManifestResourceStream("KNE.BuildSource.zip")
        ?? throw new InvalidOperationException("В этой версии KNE отсутствует набор исходников для экспорта. Пересоберите редактор.")) { }

    internal GameBuildExporter(Func<Stream> openSource) => this.openSource = openSource;

    public Task<GameBuildResult> BuildAsync(ProjectInfo project, ProjectBuildSettings settings, string outputRoot,
        bool test = false, Action<string>? log = null, CancellationToken token = default) => Task.Run(() => BuildCoreAsync(project, settings, outputRoot, test, log, token), token);

    internal async Task<GameBuildResult> BuildReleaseAsync(ProjectInfo project, ProjectBuildSettings options,
        string storagePath, Action<string>? log, CancellationToken token)
    {
        if (options.GameId != "" && !string.IsNullOrWhiteSpace(options.ReleasePath))
            return await BuildAsync(project, options, options.ReleasePath, log: log, token: token);

        var defaults = options with
        {
            GameId = options.GameId == "" ? Guid.NewGuid().ToString("N") : options.GameId,
            ReleasePath = string.IsNullOrWhiteSpace(options.ReleasePath)
                ? ProjectBuildSettings.DefaultOutput(project.Path, storagePath) : options.ReleasePath
        };
        // Keep first-build defaults in memory until the staged project passes native
        // inspection. A refusal must leave both build.json and project.json intact.
        if (defaults.BuildShell == "lidara")
            return await Task.Run(() => BuildCoreAsync(project, defaults, defaults.ReleasePath, false, log, token, options), token);

        await ProjectBuildSettingsStore.SaveCheckedAsync(project.Path, defaults, ProjectExeMetadata.From(options), token: token);
        return await BuildAsync(project, defaults, defaults.ReleasePath, log: log, token: token);
    }

    private async Task<GameBuildResult> BuildCoreAsync(ProjectInfo project, ProjectBuildSettings settings, string outputRoot,
        bool test, Action<string>? log, CancellationToken token, ProjectBuildSettings? pendingDefaultsFor = null)
    {
        project = await ProjectLoader.LoadProjectAsync(project.Path, token).ConfigureAwait(false);
        settings = ProjectBuildMetadata.Read(project.Path).Apply(settings);
        settings.Validate();
        if (settings.GameId == "") throw new InvalidDataException("Сначала сохраните параметры сборки проекта.");
        outputRoot = ValidateOutput(project.Path, outputRoot);
        // Compilation and project enumeration do not execute scripts/plugins.
#if KNE_NATIVE_EDITOR
        // The native player inspects the exact staged copy before publication.
        if (settings.BuildShell != "lidara") throw new InvalidDataException("Выберите оболочку сборки Lidara.UI.");
#else
        _ = GameScripts.Load(project);
#endif
        var (leaf, executable) = OutputNames(project.CreationName, settings, test);
        string destination = PathSafety.ResolveRelative(outputRoot, leaf);
        if (Directory.Exists(destination) && !OwnedBy(destination, settings.GameId)) throw new IOException("Папка билда содержит посторонние файлы: " + destination);
        Directory.CreateDirectory(outputRoot);
        string stage = PathSafety.ResolveRelative(outputRoot, ".kne-build-" + Guid.NewGuid().ToString("N"));
        string root = Path.Combine(stage, "source"), publish = Path.Combine(stage, "payload"), result = Path.Combine(stage, "result");
        try
        {
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(result);
            string source;
            bool native = settings.BuildShell == "lidara";
            using (var archive = native ? HostBinary.Assembly.GetManifestResourceStream("KNE.NativeSource.zip")
                ?? throw new InvalidDataException("Нет исходников Lidara.UI.") : openSource())
            {
                using (var zip = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true))
                    source = ExtractPlayerSource(zip, root, token);
                if (!test)
                {
                    // Keep the license notices and exact KNE inputs beside the game even for single-file exports.
                    // This archive predates staging the project's content and therefore contains only KNE files.
                    archive.Position = 0;
                    string runtimeSourceDirectory = Path.Combine(result, "runtime-source");
                    Directory.CreateDirectory(runtimeSourceDirectory);
                    if (native)
                    {
                        foreach (var file in new[] { "LICENSE", "LICENSE-EXCEPTION" })
                            File.Copy(Path.Combine(root, file), Path.Combine(runtimeSourceDirectory, file));
                        File.Copy(Path.Combine(root, "src", "Lidara.UI", "LICENSE"), Path.Combine(runtimeSourceDirectory, "LICENSE-Lidara.UI"));
                    }
                    using var runtimeSource = File.Create(Path.Combine(runtimeSourceDirectory, "KNE-Runtime-Source.zip"));
                    await archive.CopyToAsync(runtimeSource, token).ConfigureAwait(false);
                }
            }
            // Only the entry project receives game data and EXE properties. Sibling
            // projects inherit the shared SDK and props from src, never KnePlayer.props.
            string game = Path.Combine(source, "PlayerContent"); Directory.CreateDirectory(game);
            await CopyProjectAsync(project, game, token, native).ConfigureAwait(false);
            // Validate exactly the staged sources with the same reader as the player,
            // before encryption, publishing or replacing any previous build.
            if (native) await RunToolAsync(NativePlayerPath, ["--inspect", game], source, log, token).ConfigureAwait(false);
            if (pendingDefaultsFor != null)
            {
                if (ProjectBuildSettingsStore.Load(project.Path) != pendingDefaultsFor)
                    throw new IOException("Параметры сборки изменились во время проверки проекта. Повторите сборку.");
                await ProjectBuildSettingsStore.SaveCheckedAsync(project.Path, settings,
                    ProjectExeMetadata.From(pendingDefaultsFor), token: token).ConfigureAwait(false);
            }
            bool encrypt = !test && project.Engine.Security.EncryptScripts;
            byte[]? key = encrypt ? System.Security.Cryptography.RandomNumberGenerator.GetBytes(32) : null;
#if !KNE_NATIVE_EDITOR
            bool cache = !native && SceneCompilationCache.Write(game, Path.Combine(source, "kne-scenes.bin"), key, token);
#endif
            if (key != null)
            {
                await ScriptProtection.EncryptProjectAsync(game, key, token).ConfigureAwait(false);
                await File.WriteAllBytesAsync(Path.Combine(source, "kne-script-key.bin"), key, token).ConfigureAwait(false);
            }
            bool icon = !string.IsNullOrWhiteSpace(project.Configuration.Metadata?.Icon);
#if KNE_NATIVE_EDITOR
            if (icon) NativeImages.WriteIcon(project.Path,project.Configuration.Metadata!.Icon!,Path.Combine(source,"game.ico"));
#else
            if (icon) await StaTask.Run(() => ProjectIcon.WriteExeIcon(project.Path, project.Configuration.Metadata!.Icon!, Path.Combine(source, "game.ico"))).ConfigureAwait(false);
#endif
            var manifest = new PlayerManifest(settings.GameId, project.Title, settings.EffectiveSaveLocation, settings.ReleaseMode, settings.Author, settings.Team, settings.Version, Guid.NewGuid().ToString("N"), test);
            await File.WriteAllTextAsync(Path.Combine(source, "kne-player.json"), JsonSerializer.Serialize(manifest), token).ConfigureAwait(false);
            if (!native && settings.ReleaseMode == "single_file")
            {
                ZipFile.CreateFromDirectory(game, Path.Combine(source, "kne-game.zip"), CompressionLevel.Optimal, false);
                Directory.Delete(game, true);
            }
            var properties = CreatePlayerProperties(project.Title, settings);
            if (encrypt) properties.Root!.Add(new XElement("ItemGroup", new XElement("EmbeddedResource", new XAttribute("Include", "kne-script-key.bin"), new XAttribute("LogicalName", "KNE.ScriptKey"))));
#if !KNE_NATIVE_EDITOR
            if (cache) properties.Root!.Add(new XElement("ItemGroup", new XElement("EmbeddedResource", new XAttribute("Include", "kne-scenes.bin"), new XAttribute("LogicalName", SceneCompilationCache.ResourceName))));
#endif
            if (icon) properties.Root!.Add(new XElement("PropertyGroup", new XElement("ApplicationIcon", "game.ico")));
            if (!string.IsNullOrWhiteSpace(project.Configuration.GameInfo?.Description))
            {
                properties.Root!.Element("PropertyGroup")!.Element("Description")!.Value = EscapeProperty(project.Configuration.GameInfo.Description);
                properties.Root!.Element("PropertyGroup")!.Element("AssemblyTitle")!.Value = EscapeProperty(project.Configuration.GameInfo.Description);
            }
            properties.Save(Path.Combine(source, "KnePlayer.props"));
            log?.Invoke("Публикация Windows x64 · " + settings.ReleaseMode);
            await RunToolAsync("dotnet", PublishArguments(source, publish, settings), source, log, token).ConfigureAwait(false);
            string appHost = Path.Combine(publish, "Game.exe");
            if (!File.Exists(appHost)) throw new IOException("Публикация не создала Game.exe.");
            // The apphost locates Game.dll by its embedded name. Keep the managed identity for WPF resources.
            if (executable != "Game.exe")
            {
                string targetExe = Path.Combine(publish, executable);
                if (executable.Equals("Game.exe", StringComparison.OrdinalIgnoreCase))
                {
                    string temporaryExe = Path.Combine(stage, "apphost.exe");
                    File.Move(appHost, temporaryExe);
                    appHost = temporaryExe;
                }
                File.Move(appHost, targetExe);
            }
            string? packageName = null;
            if (!test && settings.ReleaseMode == "msix")
            {
                packageName = Path.ChangeExtension(executable, ".msix");
                await MsixPackage.CreateAsync(publish, Path.Combine(result, packageName), manifest, settings.FourPartVersion, log, token, executable).ConfigureAwait(false);
            }
            else
            {
                if (!test && settings.ReleaseMode is "framework_dependent" or "self_contained" or "portable")
                { packageName = Path.ChangeExtension(executable, ".zip"); ZipFile.CreateFromDirectory(publish, Path.Combine(result, packageName), CompressionLevel.Optimal, false); }
            }
            Directory.Move(publish, Path.Combine(result, "game"));
            await File.WriteAllTextAsync(Path.Combine(result, ".kne-build.json"), JsonSerializer.Serialize(new { manifest.GameId }), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            string backup = destination + ".old-" + Guid.NewGuid().ToString("N");
            bool previous = Directory.Exists(destination);
            // The archive must stay pristine. Carry over local data only to the
            // unpacked installation. A failed copy leaves the old build intact.
            if (previous)
            {
                foreach (string folder in new[] { "saves", "data" })
                {
                    string from = Path.Combine(destination, "game", folder);
                    if (Directory.Exists(from)) CopyLocalData(from, Path.Combine(result, "game", folder), token);
                }
            }
            if (previous) { if (!OwnedBy(destination, settings.GameId)) throw new IOException("Папка билда изменилась во время сборки."); Directory.Move(destination, backup); }
            try { Directory.Move(result, destination); }
            catch { if (previous) Directory.Move(backup, destination); throw; }
            if (previous) DeleteStage(outputRoot, backup);
            return new(destination, Path.Combine(destination, "game", executable), packageName == null ? null : Path.Combine(destination, packageName));
        }
        finally { DeleteStage(outputRoot, stage); }
    }

    private static void CopyLocalData(string from, string to, CancellationToken token)
    {
        PathSafety.RejectLinks(from);
        Directory.CreateDirectory(to);
        foreach (var item in new DirectoryInfo(from).EnumerateFileSystemInfos())
        {
            token.ThrowIfCancellationRequested();
            PathSafety.RejectLinks(item.FullName);
            string target = Path.Combine(to, item.Name);
            if (item is DirectoryInfo) CopyLocalData(item.FullName, target, token);
            else File.Copy(item.FullName, target);
        }
    }

    internal static (string Directory, string Executable) OutputNames(string title, ProjectBuildSettings settings, bool test)
    {
        var invalid = Path.GetInvalidFileNameChars();
        string name = string.Concat(title.Select(character => invalid.Contains(character) ? '_' : character)).Trim().TrimEnd('.', ' ');
        if (name.Length == 0) name = "Проект";
        if (name.Length > 180) name = name[..(char.IsHighSurrogate(name[179]) ? 179 : 180)].TrimEnd('.', ' ');
        try { PathSafety.ValidateFileName(name); }
        catch (ArgumentException) { name = "_" + name; }
        string directory = settings.UseProjectNameForBuild ? (test ? "test-" : "") + name : (test ? "test-" : "release-") + settings.ReleaseMode;
        return (directory, name + ".exe");
    }

    internal static string ValidateOutput(string projectPath, string outputRoot)
    {
        if (string.IsNullOrWhiteSpace(outputRoot) || !Path.IsPathFullyQualified(outputRoot)) throw new ArgumentException("Укажите полный путь к папке билда.");
        string path = PathSafety.NormalizeDirectory(outputRoot), project = PathSafety.NormalizeDirectory(projectPath);
        PathSafety.RejectLinks(path);
        if (path.Equals(project, StringComparison.OrdinalIgnoreCase) || path.StartsWith(project + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || project.StartsWith(path + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || Path.GetPathRoot(path) == path)
            throw new ArgumentException("Билд должен находиться в отдельной папке вне проекта, не в корне диска и не в папке-предке проекта.");
        return path;
    }

    // A reused MSBuild node for a referenced library can keep the redirected
    // output pipe open after publish exits. Scope its lifetime to this export.
    internal static string NativePlayerPath => Path.Combine(AppContext.BaseDirectory, "NativePlayer", "KNE.Player.Native.exe");

    internal static string[] PublishArguments(string source, string publish, ProjectBuildSettings settings) =>
        ["publish", Path.Combine(source, settings.BuildShell == "lidara" ? "KNE.Player.Native.csproj" : "KNE.csproj"), "-c", "Release", "-r", "win-x64", "--self-contained",
            settings.ReleaseMode == "framework_dependent" ? "false" : "true", "-p:KnePlayerBuild=true",
            // KnePlayer.props applies only to Game. Pass the symbol policy to
            // every project, otherwise the SDK can leave a PDB beside a single EXE.
            "-p:DebugType=embedded",
#if KNE_LIDARA_EXPORT
            "-p:KneLidaraExport=true",
#endif
            "-nr:false", "-o", publish, "--verbosity", "minimal"];

    internal static XDocument CreatePlayerProperties(string title, ProjectBuildSettings settings)
    {
        static string Escape(string text) => text.Replace("%", "%25").Replace("$", "%24").Replace("@", "%40").Replace(";", "%3B").Replace("'", "%27").Replace("(", "%28").Replace(")", "%29").Replace("?", "%3F").Replace("*", "%2A");
        var group = new XElement("PropertyGroup",
            new XElement("DefaultItemExcludes", "$(DefaultItemExcludes);PlayerContent/**/*"),
            new XElement("AssemblyTitle", Escape(title)),
            new XElement("Product", Escape(title)), new XElement("Title", Escape(title)), new XElement("Description", Escape(title + " · " + settings.Author)),
            new XElement("Company", Escape(string.IsNullOrWhiteSpace(settings.Team) ? settings.Author : settings.Team)), new XElement("Authors", Escape(settings.Author)),
            new XElement("Copyright", Escape(settings.Author)), new XElement("Version", settings.FourPartVersion), new XElement("FileVersion", settings.FourPartVersion), new XElement("AssemblyVersion", settings.FourPartVersion),
            new XElement("InformationalVersion", settings.Version), new XElement("IncludeSourceRevisionInInformationalVersion", "false"),
            new XElement("PublishTrimmed", "false"), new XElement("DebugType", "embedded"));
        if (settings.ReleaseMode == "single_file")
        { group.Add(new XElement("PublishSingleFile", "true"), new XElement("IncludeNativeLibrariesForSelfExtract", "true"), new XElement("IncludeAllContentForSelfExtract", "true"), new XElement("EnableCompressionInSingleFile", "true")); }
        var items = new XElement("ItemGroup", new XElement("EmbeddedResource", new XAttribute("Include", "kne-player.json"), new XAttribute("LogicalName", "KNE.Player.json")));
        items.Add(new XElement("AssemblyMetadata", new XAttribute("Include", "KNE.EngineVersion"),
            new XAttribute("Value", HostBinary.Assembly.GetName().Version!.ToString())));
        items.Add(new XElement("Compile", new XAttribute("Remove", "PlayerContent/**/*.cs")), new XElement("Page", new XAttribute("Remove", "PlayerContent/**/*.xaml")));
        if (settings.BuildShell != "lidara" && settings.ReleaseMode == "single_file") items.Add(new XElement("EmbeddedResource", new XAttribute("Include", "kne-game.zip"), new XAttribute("LogicalName", "KNE.Game.zip")));
        else items.Add(new XElement("Content", new XAttribute("Include", "PlayerContent/**/*"), new XElement("Link", "project/%(RecursiveDir)%(Filename)%(Extension)"), new XElement("CopyToPublishDirectory", "PreserveNewest")));
        return new(new XElement("Project", group, items));
    }
    private static string EscapeProperty(string text) => text.Replace("%", "%25").Replace("$", "%24").Replace("@", "%40").Replace(";", "%3B").Replace("'", "%27").Replace("(", "%28").Replace(")", "%29").Replace("?", "%3F").Replace("*", "%2A");

    internal static async Task CopyProjectAsync(ProjectInfo project, string target, CancellationToken token, bool native = false)
    {
        string saves = project.Engine.Performance.ResolveSavesPath(project.Path);
        foreach (string file in ProjectLoader.EnumerateFiles(project.Path, token).Files)
        {
            token.ThrowIfCancellationRequested();
            if (file.StartsWith(saves + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
            string relative = Path.GetRelativePath(project.Path, file).Replace('\\', '/');
            bool privateFolder = relative.Split('/').Any(part => new[] { ".git", ".hg", ".svn", ".vs", ".idea", ".agents", ".codex" }.Contains(part, StringComparer.OrdinalIgnoreCase));
            bool localCache = relative.StartsWith(".kne/", StringComparison.OrdinalIgnoreCase) && !relative.StartsWith(".kne/plugin-assets/", StringComparison.OrdinalIgnoreCase);
            if (native && relative.StartsWith("data/", StringComparison.OrdinalIgnoreCase) || privateFolder || localCache || relative.Equals("engine/build.json", StringComparison.OrdinalIgnoreCase) ||
                relative.Equals("log.txt", StringComparison.OrdinalIgnoreCase) || relative.StartsWith("saves/", StringComparison.OrdinalIgnoreCase)) continue;
            string destination = PathSafety.ResolveRelative(target, relative); Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            using var input = File.OpenRead(file); using var output = File.Create(destination); await input.CopyToAsync(output, token).ConfigureAwait(false);
        }
        // Do not distribute the developer's absolute save path.
        if (native && !File.Exists(Path.Combine(target, "engine", "performance.json"))) return;
        var performance = PerformanceSettingsStore.LoadProject(target); performance.SavesPath = "saves";
        await PerformanceSettingsStore.SaveProjectAsync(target, performance, token).ConfigureAwait(false);
    }

    internal static string ExtractPlayerSource(ZipArchive zip, string root, CancellationToken token)
    {
        // Check the whole inventory before writing any files. The index detects
        // incomplete archives, including libraries reached only through another project.
        const string index = "kne-source.files";
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            string path = entry.FullName.Replace('\\', '/');
            foreach (string part in path.Split('/')) PathSafety.ValidateFileName(part);
            if (!files.Add(path)) throw new InvalidDataException("Повторяющийся путь в исходниках KNE: " + path);
        }

        static InvalidDataException Missing(string path) =>
            new($"В архиве исходников KNE отсутствует {path}. Пересоберите редактор.");
        bool native = files.Contains("src/KNE.Player.Native/KNE.Player.Native.csproj");
        string[] required = native ? ["src/KNE.Player.Native/Program.cs", "src/KNE/Runtime/ScriptProtection.cs", "src/Lidara.UI/LICENSE"]
            : ["src/KNE/KNE.csproj", "src/KNE/BuildSource.targets"];
        foreach (string path in required.Concat(new[] { "src/global.json",
            "src/Directory.Build.props", "src/Directory.Packages.props", "LICENSE", "LICENSE-EXCEPTION" }))
            if (!files.Contains(path)) throw Missing(path);

        var inventory = zip.GetEntry(index) ?? throw Missing(index);
        files.Remove(index);
        using (var reader = new StreamReader(inventory.Open()))
        {
            while (reader.ReadLine() is { } line)
            {
                string path = line.Replace('\\', '/');
                if (!files.Remove(path)) throw Missing(path);
            }
        }
        if (files.Count > 0) throw new InvalidDataException("Файл вне списка исходников KNE: " + files.First());
        ExtractZip(zip, root, token);
        return Path.Combine(root, "src", native ? "KNE.Player.Native" : "KNE");
    }

    internal static void ExtractZip(ZipArchive zip, string root, CancellationToken token)
    {
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            string file = PathSafety.ResolveRelative(root, entry.FullName);
            if (entry.FullName.EndsWith('/')) { Directory.CreateDirectory(file); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!); entry.ExtractToFile(file, false);
        }
    }

    private static bool OwnedBy(string directory, string gameId)
    {
        string marker = PathSafety.ResolveRelative(directory, ".kne-build.json");
        try { using var json = JsonDocument.Parse(File.ReadAllText(marker)); return json.RootElement.GetProperty("GameId").GetString() == gameId; }
        catch (Exception error) when (error is IOException or JsonException or KeyNotFoundException or InvalidOperationException) { return false; }
    }

    private static void DeleteStage(string root, string path)
    {
        path = PathSafety.EnsureInside(root, path); if (Directory.Exists(path)) Directory.Delete(path, true);
    }

    internal static async Task RunToolAsync(string executable, IEnumerable<string> arguments, string workingDirectory, Action<string>? log, CancellationToken token)
    {
        var info = new ProcessStartInfo(executable) { WorkingDirectory = workingDirectory, UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8 };
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new IOException("Не удалось запустить " + executable);
        var tail = new Queue<string>(); object sync = new();
        async Task Drain(StreamReader reader) { while (await reader.ReadLineAsync(token).ConfigureAwait(false) is { } line) { if (line.Length > 2000) line = line[..2000]; lock (sync) { if (tail.Count == 12) tail.Dequeue(); tail.Enqueue(line); } log?.Invoke(line); } }
        try { await Task.WhenAll(Drain(process.StandardOutput), Drain(process.StandardError), process.WaitForExitAsync(token)).ConfigureAwait(false); }
        catch { if (!process.HasExited) process.Kill(true); await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false); throw; }
        // Inspection uses the bundled player, before dotnet or MakeAppx runs.
        // Switching the game shell is an explicit choice, never a build retry.
        if (process.ExitCode != 0 && executable == NativePlayerPath)
        {
            var detail = tail.LastOrDefault() ?? "";
            if (process.ExitCode == UnsupportedProjectException.ExitCode)
                throw new IOException($"Проект несовместим с Lidara.UI. {detail} В параметрах проекта откройте «Релизный билд» и выберите WPF в поле «Оболочка сборки».");
            throw new IOException("Не удалось проверить проект для Lidara.UI. " + tail.FirstOrDefault());
        }
        if (process.ExitCode != 0) throw new IOException($"{Path.GetFileName(executable)} завершился с кодом {process.ExitCode}. Для экспорта нужен .NET 11 SDK, для MSIX — Windows SDK (MakeAppx.exe).\n" + string.Join("\n", tail));
    }
}
