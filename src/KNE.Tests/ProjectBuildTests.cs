// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Xunit;

namespace KNE.Tests;

public sealed partial class ProjectBuildTests
{
    [Fact]
    public void EmbeddedPlayer_UsesTheSameStableSdkAndTargetAsTheEditor()
    {
        // Export runs dotnet in a temporary directory, outside the checkout.
        // Inspect the actual payload shipped in the editor, including its SDK selector.
        using var stream = typeof(GameBuildExporter).Assembly.GetManifestResourceStream("KNE.BuildSource.zip");
        Assert.NotNull(stream);
        using var archive = new ZipArchive(stream);
        Assert.NotNull(archive.GetEntry("src/KNE/Player/UnsupportedProjectException.cs"));
        using var selector = archive.GetEntry("src/global.json")!.Open();
        using var sdk = JsonDocument.Parse(selector);
        var options = sdk.RootElement.GetProperty("sdk");
        Assert.Equal("11.0.100", options.GetProperty("version").GetString());
        Assert.Equal("latestFeature", options.GetProperty("rollForward").GetString());
        Assert.False(options.GetProperty("allowPrerelease").GetBoolean());
        using var source = archive.GetEntry("src/KNE/KNE.csproj")!.Open();
        Assert.Equal("net11.0-windows", XDocument.Load(source).Descendants("TargetFramework").Single().Value);
        Assert.Equal(11, Environment.Version.Major);
    }

    [Fact]
    public void GraphCache_ProtectsTheArtifactAndRejectsChangedSourceOrPayload()
    {
        using var fixture = new TempProject();
        var graph = VisualScript.Create();
        string source = graph.Serialize();
        fixture.Write("scene.knegraph", source);
        string destination = Path.Combine(fixture.Root, "scene-cache.bin");
        byte[] key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        Assert.True(SceneCompilationCache.Write(fixture.ProjectPath, destination, key, CancellationToken.None));
        byte[] payload = File.ReadAllBytes(destination);
        Assert.True(payload.AsSpan().IndexOf("KNESRC01"u8) >= 0);
        Assert.Equal(graph.Compile(), Read(source, payload));
        Assert.Null(Read(source + " ", payload));
        payload[^1] ^= 0x80;
        Assert.Null(Read(source, payload));

        string? Read(string content, byte[] cache)
        {
            using var stream = new MemoryStream(cache);
            return SceneCompilationCache.Read(stream, "scene.knegraph", content, key);
        }
    }

    [Fact]
    public void OriginalProjectNameIsUsedForExeEvenWithoutNamedOutputFolder()
    {
        var settings = new ProjectBuildSettings { ReleaseMode = "portable" };
        Assert.Equal(("release-portable", "Ответ Совы.exe"), GameBuildExporter.OutputNames("Ответ Совы", settings, false));
        Assert.Equal(("test-portable", "Ответ Совы.exe"), GameBuildExporter.OutputNames("Ответ Совы", settings, true));
        Assert.Equal(("Ответ Совы", "Ответ Совы.exe"), GameBuildExporter.OutputNames("Ответ Совы", settings with { UseProjectNameForBuild = true }, false));
    }
    [Fact]
    public async Task Settings_LegacyDefaultsAndAtomicValidationKeepVmAndStableGameIdentity()
    {
        using var fixture = new TempProject(); string path = Path.Combine(fixture.ProjectPath, "engine", "build.json");
        Assert.False(File.Exists(path)); Assert.Equal("vm", ProjectBuildSettingsStore.Load(fixture.ProjectPath).TestMode); Assert.False(File.Exists(path));
        await ProjectBuildSettingsStore.SaveAsync(fixture.ProjectPath, new() { Author = "A & Б", Team = "Team", Version = "2.3.4" });
        var saved = ProjectBuildSettingsStore.Load(fixture.ProjectPath); Assert.True(Guid.TryParseExact(saved.GameId, "N", out _)); Assert.Equal("A & Б", saved.Author);
        byte[] before = File.ReadAllBytes(path);
        foreach (var invalid in new[] { saved with { TestMode = "bad" }, saved with { ReleaseMode = "bad" }, saved with { Version = "1.2.65536" }, saved with { TestMode = "standalone", TestPath = "relative" }, saved with { SaveLocation = "bad" }, saved with { GameId = "../escape" } })
        { await Assert.ThrowsAsync<InvalidDataException>(() => ProjectBuildSettingsStore.SaveAsync(fixture.ProjectPath, invalid)); Assert.Equal(before, File.ReadAllBytes(path)); }
        await ProjectBuildSettingsStore.SaveAsync(fixture.ProjectPath, saved with { Version = "2.3.5" }); Assert.Equal(saved.GameId, ProjectBuildSettingsStore.Load(fixture.ProjectPath).GameId);
    }

    [Theory]
    [InlineData("framework_dependent", "false", "appdata")]
    [InlineData("self_contained", "true", "appdata")]
    [InlineData("single_file", "true", "appdata")]
    [InlineData("msix", "true", "appdata")]
    [InlineData("portable", "true", "local")]
    public void Profiles_SetRuntimeStorageMetadataAndNeverEnableTrimming(string mode, string runtime, string location)
    {
        var settings = new ProjectBuildSettings { ReleaseMode = mode, Author = "Nick & <author>", Team = "Команда", Version = "2.3.4" };
        var args = GameBuildExporter.PublishArguments("C:\\src", "C:\\publish", settings); int self = Array.IndexOf(args, "--self-contained"); Assert.Equal(runtime, args[self + 1]); Assert.Contains("win-x64", args); Assert.Contains("-p:KnePlayerBuild=true", args);
        Assert.Contains("-p:DebugType=embedded", args);
        Assert.Contains("-nr:false", args);
        var props = GameBuildExporter.CreatePlayerProperties("Игра & <title>", settings); var group = props.Root!.Element("PropertyGroup")!;
        Assert.Equal("false", group.Element("PublishTrimmed")!.Value); Assert.Equal("2.3.4.0", group.Element("FileVersion")!.Value); Assert.Equal(settings.Team, group.Element("Company")!.Value); Assert.Equal(settings.Author, group.Element("Copyright")!.Value); Assert.Equal("Игра & <title>", group.Element("Product")!.Value);
        Assert.Equal(mode == "single_file", group.Element("PublishSingleFile")?.Value == "true"); Assert.Equal(location, settings.EffectiveSaveLocation);
        Assert.Contains("PlayerContent/**/*", group.Element("DefaultItemExcludes")!.Value);
        Assert.Contains(props.Root.Elements("ItemGroup").SelectMany(items => items.Elements("Compile")), item => item.Attribute("Remove")?.Value == "PlayerContent/**/*.cs");
        if (mode == "single_file") { Assert.Equal("true", group.Element("EnableCompressionInSingleFile")!.Value); Assert.Equal("true", group.Element("IncludeAllContentForSelfExtract")!.Value); Assert.Contains("KNE.Game.zip", props.ToString()); }
        if (mode == "msix") { var manifest = MsixPackage.Manifest(new(Guid.NewGuid().ToString("N"), "Игра", location, mode, "Nick", "Команда", "2.3.4"), settings.FourPartVersion); Assert.Contains("Windows.FullTrustApplication", manifest.ToString()); Assert.Contains("2.3.4.0", manifest.ToString()); Assert.Contains("Команда", manifest.ToString()); }
    }

    [Fact]
    public void Paths_DefaultBesideStorageAndProject_RejectRecursiveBuildsAndKeepPortableSavesLocal()
    {
        Assert.Equal("C:\\work\\output\\Game", ProjectBuildSettings.DefaultOutput("C:\\work\\projects\\Game", "C:\\work\\projects"));
        Assert.Equal("C:\\work\\output\\Game", ProjectBuildSettings.DefaultOutput("C:\\work\\Game"));
        foreach (string output in new[] { "C:\\", "C:\\work", "C:\\work\\Game", "C:\\work\\Game\\output" }) Assert.ThrowsAny<Exception>(() => GameBuildExporter.ValidateOutput("C:\\work\\Game", output));
        Assert.Equal("C:\\output", GameBuildExporter.ValidateOutput("C:\\work\\Game", "C:\\output"));
        string id = Guid.NewGuid().ToString("N"); var game = new PlayerManifest(id, "T", "local", "portable", "A", "", "1.0");
        Assert.Equal("C:\\game\\saves", game.SavesDirectory("C:\\game", "C:\\profile"));
        Assert.Equal($"C:\\profile\\KNE\\games\\{id}\\saves", (game with { SaveLocation = "appdata" }).SavesDirectory("C:\\game", "C:\\profile"));
    }

    [Fact]
    public void ArchiveExtraction_RejectsTraversalAndDuplicateFiles()
    {
        using var fixture = new TempProject(); using var data = new MemoryStream();
        using (var zip = new ZipArchive(data, ZipArchiveMode.Create, true)) { using var text = new StreamWriter(zip.CreateEntry("../outside.txt").Open()); text.Write("bad"); }
        data.Position = 0; using var read = new ZipArchive(data); Assert.Throws<ArgumentException>(() => GameBuildExporter.ExtractZip(read, fixture.ProjectPath, default)); Assert.False(File.Exists(Path.Combine(fixture.Root, "outside.txt")));
    }

    [Fact]
    public async Task Export_RefusesForeignDestinationWithoutChangingFiles()
    {
        using var fixture = new TempProject(); string output = Path.Combine(fixture.Root, "output"); Directory.CreateDirectory(Path.Combine(output, "release-self_contained")); string sentinel = Path.Combine(output, "release-self_contained", "user.txt"); await File.WriteAllTextAsync(sentinel, "keep");
        var settings = new ProjectBuildSettings { GameId = Guid.NewGuid().ToString("N") };
        var project = await fixture.LoadAsync();
        await Assert.ThrowsAsync<IOException>(() => new GameBuildExporter().BuildAsync(project, settings, output));
        Assert.Equal("keep", File.ReadAllText(sentinel)); Assert.Single(Directory.EnumerateDirectories(output));
    }

    [Fact]
    public async Task ContentCopy_ExcludesProgressAndPrivateConfiguration_PreservesPluginAssetsAndOriginalFiles()
    {
        using var fixture = new TempProject();
        var performance = PerformanceSettingsStore.LoadProject(fixture.ProjectPath); performance.SavesPath = "custom-progress"; performance.DisableReleaseStartupLog = true; await PerformanceSettingsStore.SaveProjectAsync(fixture.ProjectPath, performance);
        string before = File.ReadAllText(Path.Combine(fixture.ProjectPath, "engine", "performance.json"));
        foreach (string file in new[] { "custom-progress/slot.json", "saves/slot.json", ".GIT/config", ".kne/private.txt", ".agents/private.txt", "log.txt" }) fixture.Write(file, "private");
        await ProjectBuildSettingsStore.SaveAsync(fixture.ProjectPath, new()); fixture.Write(".kne/plugin-assets/image.png", "asset"); fixture.Write("game/assets/obj/model.obj", "model");
        string target = Path.Combine(fixture.Root, "content"); Directory.CreateDirectory(target);
        await GameBuildExporter.CopyProjectAsync(await fixture.LoadAsync(), target, default);
        foreach (string file in new[] { "custom-progress/slot.json", "saves/slot.json", ".GIT/config", ".kne/private.txt", ".agents/private.txt", "engine/build.json", "log.txt" }) Assert.False(File.Exists(Path.Combine(target, file)), file);
        Assert.True(PerformanceSettingsStore.LoadProject(target).DisableReleaseStartupLog);
        Assert.Equal("asset", File.ReadAllText(Path.Combine(target, ".kne", "plugin-assets", "image.png"))); Assert.Equal("model", File.ReadAllText(Path.Combine(target, "game", "assets", "obj", "model.obj")));
        Assert.Equal("saves", PerformanceSettingsStore.LoadProject(target).SavesPath); Assert.Equal(before, File.ReadAllText(Path.Combine(fixture.ProjectPath, "engine", "performance.json"))); Assert.Equal("private", File.ReadAllText(Path.Combine(fixture.ProjectPath, "custom-progress", "slot.json")));
    }

    [ExportSmokeTheory]
    [InlineData("framework_dependent")]
    [InlineData("self_contained")]
    [InlineData("single_file")]
    [InlineData("portable")]
    [InlineData("msix")]
    public async Task Publish_RealPlayerRunsWithoutEditorAndKeepsExeMetadataAndSavesPolicy(string mode)
    {
        using var fixture = new TempProject(); fixture.Write("game/scenes/main.krl", "function main()\n local helper=require('game.plugins.helper')\n include_lua('game/plugins/included.lua')\n include_cs('game/plugins/smoke.cs')\n create_list('inventory',{'shield'})\n list_add('inventory','potion')\n d(nil, state.exported .. helper.suffix .. ':' .. state.scene_exported .. ':' .. list_get('inventory',0) .. ':' .. list_length('inventory') .. ':' .. build_version() .. ':' .. tostring(persistent_has('player_name')))\nend");
        fixture.Write("game/plugins/helper.vlua", VisualLua.ParseSource("return {suffix=''}").Serialize());
        fixture.Write("game/plugins/included.lua", "state.included=true");
        var extra = VisualScript.Create(); extra.FunctionName = "extra"; fixture.Write("extra.knegraph", extra.Serialize());
        fixture.Write("engine/security.json", JsonSerializer.Serialize(new ProjectSecuritySettings { EncryptScripts = true }, EngineSettings.JsonOptions));
        await PerformanceSettingsStore.SaveScenesAsync(fixture.ProjectPath, new() { Functions = new() { ["game/scenes/main.krl"] = new() { ["main"] = new() { InitialState = JsonSerializer.SerializeToElement(new { scene_exported = 7 }) } } } });
        await StaTask.Run(() =>
        {
            var image = System.Windows.Media.Imaging.BitmapSource.Create(1, 1, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[] { 0, 120, 240, 255 }, 4);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder(); png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
            using var file = File.Create(Path.Combine(fixture.ProjectPath, "icon.png")); png.Save(file);
        });
        fixture.Write("game/plugins/smoke.cs", """
            using KNE;
            public sealed class ExportPlugin : IKnePlugin
            {
                public void Execute(IPluginContext context)
                {
                    PathSafety.ValidateFileName("scene.krl");
                    if (!ResourcePaths.IsImageExtension(".PNG") || !ResourcePaths.IsAudioExtension(".m4A"))
                        throw new System.InvalidOperationException();
                    if (LuaSyntax.Parse("read_text_file")[0].Kind != LuaTokenKind.Function ||
                        InlineText.Parse("{b}Hello{/b}").Text != "Hello")
                        throw new System.InvalidOperationException();
                    // This path also runs inside the single-file player, where the graph DLL is bundled.
                    var end = new ScriptNode { Kind = ScriptNodeKind.End, EndAction = ScriptEndAction.Menu };
                    if (end.Kind != ScriptNodeKind.End || end.EndAction != ScriptEndAction.Menu ||
                        typeof(ScriptNodeKind).Assembly.GetName().Name != "KNE.Scripting.Graph" ||
                        typeof(ChoiceRequest).Assembly != typeof(ScriptNodeKind).Assembly ||
                        typeof(LogicCompiler).Assembly.GetName().Name != "KNE.Scripting.Compiler" ||
                        typeof(ExposedShaderParameter).Assembly.GetName().Name != "KNE.Shaders.Compiler" ||
                        !ShaderCompiler.Compile(ShaderCompiler.Create()).IsIdentity ||
                        CalculationCompiler.Expression("1") != "1" ||
                        typeof(LogicSettings).Assembly != typeof(ScriptNodeKind).Assembly ||
                        new CommandDefaults(ScriptNodeKind.TimedChoice).ChoiceSettings?.DefaultOption != 1)
                        throw new System.InvalidOperationException();
                    var config = new ProjectConfiguration { LegacyName = "exported game" };
                    context.Set("exported", config.DisplayName("missing"));
                }
            }
            """);
        fixture.Write("saves/private.json", "developer-progress"); fixture.Write(".kne/private.txt", "private"); fixture.Write(".git/config", "private"); fixture.Write(".kne/plugin-assets/resource.txt", "asset");
        var settings = new ProjectBuildSettings { GameId = Guid.NewGuid().ToString("N"), ReleaseMode = mode, Author = "Автор $(UNDEFINED); 100%", Team = "Команда", Version = "2.3.4", ReleasePath = Path.Combine(fixture.Root, "Сборка проекта"), UseProjectNameForBuild = mode != "portable" };
        await ProjectBuildSettingsStore.SaveAsync(fixture.ProjectPath, settings);
        var project = await fixture.LoadAsync();
        const string jsonAuthor = "Из project.json $(UNDEFINED); 100%", jsonTeam = "JSON team", jsonVersion = "3.4.5";
        const string displayTitle = "Название после переименования";
        string projectFile = Path.Combine(fixture.ProjectPath, "project.json"); var projectJson = JsonNode.Parse(File.ReadAllText(projectFile))!;
        projectJson["metadata"]!["author"] = jsonAuthor; projectJson["metadata"]!["team"] = jsonTeam; projectJson["metadata"]!["version"] = jsonVersion;
        projectJson["metadata"]!["icon"] = "icon.png"; projectJson["metadata"]!["default_language"] = "en";
        projectJson["metadata"]!["name"] = displayTitle;
        projectJson["game_info"]!["title"] = displayTitle;
        if (mode == "portable") projectJson["metadata"]!.AsObject().Remove("creation_name");
        projectJson["game_info"]!["description"] = "A protected game $(UNDEFINED); 100%";
        File.WriteAllText(projectFile, projectJson.ToJsonString(ProjectConfiguration.JsonOptions));
        var logs = new List<string>();
        GameBuildResult built;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        try { built = await new GameBuildExporter().BuildAsync(project, settings, settings.ReleasePath, log: line => { lock (logs) logs.Add(line); }, token: timeout.Token); }
        catch (Exception error) { throw new Exception(error + "\n" + string.Join("\n", logs)); }
        Assert.Equal(settings.UseProjectNameForBuild ? "Новелла с пробелами" : "release-portable", Path.GetFileName(built.Directory));
        Assert.Equal("Новелла с пробелами.exe", Path.GetFileName(built.Executable));
        if (built.Package != null)
            Assert.Equal(mode == "msix" ? "Новелла с пробелами.msix" : "Новелла с пробелами.zip", Path.GetFileName(built.Package));
        Assert.Equal(settings.UseProjectNameForBuild, ProjectBuildSettingsStore.Load(fixture.ProjectPath).UseProjectNameForBuild);
        var metadata = FileVersionInfo.GetVersionInfo(built.Executable);
        Assert.Equal("3.4.5.0", metadata.FileVersion); Assert.Equal(jsonAuthor, metadata.LegalCopyright); Assert.Equal(jsonTeam, metadata.CompanyName); Assert.Equal(displayTitle, metadata.ProductName);
        Assert.Equal("A protected game $(UNDEFINED); 100%", metadata.FileDescription);
        if (mode != "single_file") Assert.True(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(built.Executable)!, "project", "game", "scenes", "main.krl")).AsSpan().StartsWith("KNESRC01"u8));
        Assert.Contains("include_cs", File.ReadAllText(Path.Combine(fixture.ProjectPath, "game/scenes/main.krl")));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(built.Executable)!, "project", "saves", "private.json")));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(built.Executable)!, "project", "engine", "build.json")));
        if (mode == "single_file")
        {
            var publishedNames = Directory.GetFiles(Path.GetDirectoryName(built.Executable)!).Select(Path.GetFileName);
            Assert.Equal(new[] { Path.GetFileName(built.Executable) }, publishedNames);
        }
        else
        {
            var folder = Path.GetDirectoryName(built.Executable)!;
            Assert.Empty(Directory.GetFiles(folder, "*AvalonEdit*.dll", SearchOption.AllDirectories));
            Assert.DoesNotContain("AvalonEdit", File.ReadAllText(Path.Combine(folder, "Game.deps.json")), StringComparison.OrdinalIgnoreCase);
            using var playerAssembly = File.OpenRead(Path.Combine(Path.GetDirectoryName(built.Executable)!, "Game.dll"));
            using var playerMetadata = new PEReader(playerAssembly);
            var manifest = playerMetadata.GetMetadataReader();
            Assert.Equal("Game", manifest.GetString(manifest.GetAssemblyDefinition().Name));
            AssertLegacyGameBinding(Path.GetDirectoryName(built.Executable)!, fixture.ProjectPath);
            Assert.DoesNotContain(manifest.ManifestResources, entry =>
                manifest.GetString(manifest.GetManifestResource(entry).Name) == "KNE.BuildSource.zip");
            Assert.Contains(manifest.ManifestResources, entry =>
                manifest.GetString(manifest.GetManifestResource(entry).Name) == SceneCompilationCache.ResourceName);
            Assert.NotNull(built.Package);
            using var zip = ZipFile.OpenRead(built.Package!);
            string executable = Path.GetFileName(built.Executable);
            if (mode == "msix")
            {
                using var packageManifest = zip.GetEntry("AppxManifest.xml")!.Open();
                XNamespace appx = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
                Assert.Equal(executable, (string?)XDocument.Load(packageManifest).Descendants(appx + "Application").Single().Attribute("Executable"));
                Assert.Contains(executable, zip.Entries.Where(entry => entry.FullName.EndsWith(".exe")).Select(entry => Uri.UnescapeDataString(entry.FullName)));
            }
            else Assert.Contains(zip.Entries, entry => entry.FullName == executable);
            Assert.DoesNotContain(zip.Entries, entry => entry.FullName.Contains("private", StringComparison.Ordinal));
        }
        Assert.Equal(mode != "framework_dependent" && mode != "single_file", File.Exists(Path.Combine(Path.GetDirectoryName(built.Executable)!, "coreclr.dll")));
        string shipped = Path.Combine(built.Directory, "runtime-source", "KNE-Runtime-Source.zip");
        using (var original = OpenEditorSources())
            Assert.Equal(System.Security.Cryptography.SHA256.HashData(original), System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(shipped)));
        using (var runtimeSource = ZipFile.OpenRead(shipped))
        {
            string extracted = GameBuildExporter.ExtractPlayerSource(runtimeSource, Path.Combine(fixture.Root, "Проверка исходников"), default);
            Assert.True(File.Exists(Path.Combine(extracted, "Runtime", "Worker", "ProcessGameSession.cs")));
            AssertCleanSource(runtimeSource);
        }
        var info = new ProcessStartInfo(built.Executable) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardOutput = true, RedirectStandardError = true }; info.ArgumentList.Add("--verify-player"); info.Environment.Remove(RemoteDebugConnection.EnvironmentName);
        string binaries = Path.GetDirectoryName(built.Executable)!;
        // Snapshot the distribution before the first run creates logs and saves.
        // Keep only relative names and synthetic fixture results in the report.
        string? report = Environment.GetEnvironmentVariable("KNE_EXPORT_REPORT");
        var files = string.IsNullOrWhiteSpace(report) ? null : Directory.EnumerateFiles(built.Directory, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(built.Directory, path).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();
        if (mode != "single_file")
        {
            // Bundles embed the runtime config. Other profiles list either required
            // or included frameworks depending on the selected deployment mode.
            string config = Assert.Single(Directory.GetFiles(binaries, "*.runtimeconfig.json"));
            using var runtime = JsonDocument.Parse(File.ReadAllText(config));
            var options = runtime.RootElement.GetProperty("runtimeOptions");
            Assert.Equal("net11.0", options.GetProperty("tfm").GetString());
            var frameworks = options.GetProperty(mode == "framework_dependent" ? "frameworks" : "includedFrameworks");
            var desktop = frameworks.EnumerateArray().Single(f => f.GetProperty("name").GetString() == "Microsoft.WindowsDesktop.App");
            Assert.StartsWith("11.0.", desktop.GetProperty("version").GetString());
        }
        if (mode == "single_file")
        {
            binaries = Path.Combine(fixture.Root, "bundle");
            info.Environment["DOTNET_BUNDLE_EXTRACT_BASE_DIR"] = binaries;
        }
        using var process = Process.Start(info)!; var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(timeout.Token); } catch { process.Kill(true); throw; }
        Assert.True(process.ExitCode == 0, await stderr); using var result = JsonDocument.Parse(await stdout);
        foreach (string library in new[] { "cimgui.dll", "libSkiaSharp.dll", "SDL3.dll", "SDL3_mixer.dll", "soft_oal.dll" })
            Assert.Single(Directory.EnumerateFiles(binaries, library, SearchOption.AllDirectories));
        Assert.Empty(Directory.EnumerateFiles(binaries, "libSkiaSharp.pdb", SearchOption.AllDirectories));
        Assert.Equal("exported game:7:shield:2:3.4.5:false", result.RootElement.GetProperty("Story").GetProperty("Text").GetString());
        Assert.Equal(displayTitle, result.RootElement.GetProperty("Title").GetString());
        Assert.Equal("kne-game:" + settings.GameId, result.RootElement.GetProperty("SaveIdentity").GetString());
        string saves = result.RootElement.GetProperty("Saves").GetString()!;
        if (mode == "portable") Assert.Equal(Path.Combine(Path.GetDirectoryName(built.Executable)!, "saves"), saves);
        else Assert.Equal(new PlayerManifest(settings.GameId, "", "appdata", mode, "", "", "").SavesDirectory("unused"), saves);
        if (files != null)
        {
            Directory.CreateDirectory(report!);
            await using var target = File.Open(Path.Combine(report!, mode + ".json"), FileMode.CreateNew);
            await JsonSerializer.SerializeAsync(target, new
            {
                mode, files, metadata.FileVersion, metadata.ProductName, metadata.CompanyName, metadata.LegalCopyright,
                process.ExitCode, story = result.RootElement.GetProperty("Story").GetProperty("Text").GetString(),
                saveLocation = settings.EffectiveSaveLocation
            }, new JsonSerializerOptions { WriteIndented = true });
        }
    }
}

internal sealed class ExportSmokeTheoryAttribute : TheoryAttribute
{
    public ExportSmokeTheoryAttribute() { if (Environment.GetEnvironmentVariable("KNE_EXPORT_SMOKE") != "1") Skip = "Opt-in: publish real Windows x64 players with KNE_EXPORT_SMOKE=1."; }
}
