// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.IO.Compression;
using System.Runtime.Loader;
using System.Xml.Linq;
using Xunit;

namespace KNE.Tests;

public sealed partial class ProjectBuildTests
{
    private static void AssertLegacyGameBinding(string game, string assetRoot)
    {
        // Bind against the shipped files, not KNE.Tests' own copy of KNE.Core.
        // Streams leave the temporary export deletable before the next GC.
        var loader = new AssemblyLoadContext("Game-ba7240a", isCollectible: true);
        try
        {
            using var library = File.OpenRead(Path.Combine(game, "KNE.Core.dll"));
            var core = loader.LoadFromStream(library);
            using var assetsFile = File.OpenRead(Path.Combine(game, "KNE.Assets.dll"));
            var assets = loader.LoadFromStream(assetsFile);
            using var syntaxFile = File.OpenRead(Path.Combine(game, "KNE.Scripting.Syntax.dll"));
            var syntax = loader.LoadFromStream(syntaxFile);
            using var graphFile = File.OpenRead(Path.Combine(game, "KNE.Scripting.Graph.dll"));
            var graphAssembly = loader.LoadFromStream(graphFile);
            using var compilerFile = File.OpenRead(Path.Combine(game, "KNE.Scripting.Compiler.dll"));
            using var shaderFile = File.OpenRead(Path.Combine(game, "KNE.Shaders.Compiler.dll"));
            var shaders = loader.LoadFromStream(shaderFile);
            var compilerAssembly = loader.LoadFromStream(compilerFile);
            using var projectsFile = File.OpenRead(Path.Combine(game, "KNE.Projects.dll"));
            var projects = loader.LoadFromStream(projectsFile);
            using var contractFile = File.OpenRead(Path.Combine(game, "KNE.Runtime.Contracts.dll"));
            var contracts = loader.LoadFromStream(contractFile);
            using var runtimeFile = File.OpenRead(Path.Combine(game, "KNE.Runtime.Core.dll"));
            var runtime = loader.LoadFromStream(runtimeFile);
            Assert.Contains(runtime.GetReferencedAssemblies(), reference => reference.Name == "KNE.Runtime.Contracts");
            using var pluginFile = File.OpenRead(Path.Combine(game, "KNE.Plugins.Contracts.dll"));
            var plugins = loader.LoadFromStream(pluginFile);
            Assert.All(plugins.GetReferencedAssemblies(), reference => Assert.StartsWith("System.", reference.Name));
            using var presentationFile = File.OpenRead(Path.Combine(game, "KNE.Runtime.Presentation.dll"));
            var presentation = loader.LoadFromStream(presentationFile);
            Assert.Equal(["KNE.Runtime.Contracts"], presentation.GetReferencedAssemblies()
                .Where(reference => reference.Name!.StartsWith("KNE.", StringComparison.Ordinal)).Select(reference => reference.Name));
            using var ipcFile = File.OpenRead(Path.Combine(game, "KNE.Runtime.Ipc.dll"));
            var ipc = loader.LoadFromStream(ipcFile);
            Assert.Equal(["KNE.Runtime.Contracts"], ipc.GetReferencedAssemblies()
                .Where(reference => reference.Name!.StartsWith("KNE.", StringComparison.Ordinal)).Select(reference => reference.Name));
            using var luaFile = File.OpenRead(Path.Combine(game, "KNE.Scripting.Lua.dll"));
            var lua = loader.LoadFromStream(luaFile);
            Assert.Contains(lua.GetReferencedAssemblies(), reference => reference.Name == "NLua");
            Assert.Contains(lua.GetReferencedAssemblies(), reference => reference.Name == "KNE.Runtime.Core");
            using var storageFile = File.OpenRead(Path.Combine(game, "KNE.Persistence.dll"));
            var storage = loader.LoadFromStream(storageFile);
            Assert.Contains(storage.GetReferencedAssemblies(), reference => reference.Name == "KNE.Runtime.Contracts");
            using var app = File.OpenRead(Path.Combine(game, "Game.dll"));
            var host = loader.LoadFromStream(app);
            Assert.Contains(host.GetReferencedAssemblies(), reference => reference.Name == "KNE.Plugins.Contracts");
            Assert.Contains(host.GetReferencedAssemblies(), reference => reference.Name == "KNE.Runtime.Contracts");
            foreach (string type in new[] { "KNE.StoryAction", "KNE.FrameIdentity" })
                Assert.Same(contracts.GetType(type, true), host.GetType(type, true));
            var session = Compatibility.PluginTests.LoadLegacyPlugin(loader, "Game", "SessionContract");
            Assert.Equal("choose:2:answer:5", session.GetType("LegacySession", true)!.GetMethod("Check")!.Invoke(null, null));
            var snapshot = Compatibility.PluginTests.LoadLegacyPlugin(loader, "Game", "SessionSnapshotContract");
            Assert.True((bool)snapshot.GetType("LegacySnapshot", true)!.GetMethod("Check")!.Invoke(null, null)!);
            using var analysisFile = File.OpenRead(Path.Combine(game, "KNE.Analysis.dll"));
            var analysis = loader.LoadFromStream(analysisFile);
            Assert.Contains(host.GetReferencedAssemblies(), reference => reference.Name == "KNE.Analysis");
            Assert.Equal(["KNE.Scripting.Graph", "KNE.Scripting.Syntax"], analysis.GetReferencedAssemblies()
                .Select(reference => reference.Name!).Where(name => name.StartsWith("KNE", StringComparison.Ordinal)).Order());
            Assert.Contains(host.GetReferencedAssemblies(), reference => reference.Name == "KNE.Diagnostics");
            Assert.Contains(host.GetReferencedAssemblies(), reference => reference.Name == "Microsoft.Extensions.DependencyInjection");
            using var diagnostics = File.OpenRead(Path.Combine(game, "KNE.Diagnostics.dll"));
            Assert.NotNull(loader.LoadFromStream(diagnostics).GetType("KNE.RuntimeProfile"));
            Assert.Same(core.GetType("KNE.PathSafety", true), host.GetType("KNE.PathSafety", true));
            var old = Compatibility.PluginTests.LoadLegacyPlugin(loader, "Game", "PathSafetyContract");
            var check = old.GetType("LegacyPaths", true)!.GetMethod("Check")!;
            Assert.Equal(Path.Combine(game, "scene.krl"), check.Invoke(null, [game]));
            Assert.Same(assets.GetType("KNE.ResourcePaths", true), host.GetType("KNE.ResourcePaths", true));
            var resources = Compatibility.PluginTests.LoadLegacyPlugin(loader, "Game", "AssetsContract");
            Assert.Equal(Path.Combine(assetRoot, "icon.png"),
                resources.GetType("LegacyAssets", true)!.GetMethod("Check")!.Invoke(null, [assetRoot]));
            Assert.Same(syntax.GetType("KNE.LuaSource", true), host.GetType("KNE.LuaSource", true));
            var legacy = Compatibility.PluginTests.LoadLegacyPlugin(loader, "Game", "SyntaxContract");
            Assert.Equal("main:{b}Hello{/b}", legacy.GetType("LegacySyntax", true)!.GetMethod("Check")!.Invoke(null, null));
            foreach (string type in new[] { "ProjectConfiguration", "ProjectAuthoringMode", "ProjectMetadata", "GameInfo", "EntryPoints" })
                Assert.Same(projects.GetType("KNE." + type, true), host.GetType("KNE." + type, true));
            var configuration = Compatibility.PluginTests.LoadLegacyPlugin(loader, "Game", "ProjectsContract");
            Assert.Equal("Project:Title:start.krl", configuration.GetType("LegacyProjects", true)!.GetMethod("Check")!.Invoke(null, null));
            // Resolve the old Game-qualified type names against the actual exported library.
            foreach (string type in new[] { "ScriptNodeKind", "ScriptEndAction", "ScriptValueKind", "ScriptComparison" })
                Assert.Same(graphAssembly.GetType("KNE." + type, true), host.GetType("KNE." + type, true));
            foreach (var type in new[] { "ChoiceRequest", "ChoiceRequestOption" })
                Assert.Same(graphAssembly.GetType("KNE." + type, true), host.GetType("KNE." + type, true));
            foreach (var type in new[] { "CalculationCompiler", "LogicCompiler" })
                Assert.Same(compilerAssembly.GetType("KNE." + type, true), host.GetType("KNE." + type, true));
            var graph = Compatibility.PluginTests.LoadLegacyPlugin(loader, "Game", "GraphContract");
            Assert.Same(shaders.GetType("KNE.ExposedShaderParameter", true), host.GetType("KNE.ExposedShaderParameter", true));
            var shader = Compatibility.PluginTests.LoadLegacyPlugin(loader, "Game", "ShaderContract");
            Assert.Equal("scene:0:True", shader.GetType("LegacyShader", true)!.GetMethod("Check")!.Invoke(null, null));
            var compiler = Compatibility.PluginTests.LoadLegacyPlugin(loader, "Game", "CompilerContract");
            Assert.Equal("Ada:ChoiceRequestOption:LogicCompiler:42",
                compiler.GetType("LegacyCompiler", true)!.GetMethod("Check")!.Invoke(null, null));
            Assert.Equal("End:Boolean:NotEqual:Menu", graph.GetType("LegacyGraph", true)!.GetMethod("Check")!.Invoke(null, null));
            foreach (var type in Phase2.CommandCatalogTests.Moved)
                Assert.Same(graphAssembly.GetType(type.FullName!, true), host.GetType(type.FullName!, true));
            var settings = Compatibility.PluginTests.LoadLegacyPlugin(loader, "Game", "SettingsContract");
            Assert.Equal("Ada:ok:Name:524:source:AboveCenter:demo",
                settings.GetType("LegacySettings", true)!.GetMethod("Check")!.Invoke(null, null));
        }
        finally { loader.Unload(); }
    }

    private static Stream OpenEditorSources() =>
        typeof(GameBuildExporter).Assembly.GetManifestResourceStream("KNE.BuildSource.zip")
        ?? throw new InvalidDataException("Missing KNE.BuildSource.zip");

    // Pin the residual editor dependencies independently of MSBuild. Check
    // both the resulting archive and the checkout so omissions also fail.
    private static readonly HashSet<string> SharedEditorFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Editor/Accessibility/BlockAccessibility.cs",
        "Editor/Accessibility/CategoryIcon.cs",
        "Editor/Accessibility/CategorySymbols.cs",
        "Editor/Blocks/BlockLibrary.cs",
        "Editor/Blocks/BlockGroups.cs",
        "Editor/Blocks/LuaPalette.cs",
        "Editor/Dialogs/KneMessageBox.cs",
        "Editor/Script/ScriptDocument.LuaConversion.cs",
        "Editor/Script/ScriptDocument.cs",
        "Editor/Testing/EditorPreviewSource.cs",
        "Editor/Themes/CategoryHover.cs",
        "Editor/Themes/EditorStyles.xaml",
        "Editor/Themes/EditorTheme.cs",
        "Editor/Themes/EditorThemeCatalog.cs",
        "Editor/Themes/ScrollChrome.xaml",
        "Editor/Themes/ScrollNavigation.cs",
        "Editor/Themes/ShaderRainbow.cs",
        "Editor/Themes/Theme.xaml",
        "Editor/Welcome/WelcomeAnimation.cs",
        "Editor/Welcome/WelcomeArtCache.cs",
        "Editor/Welcome/WelcomeBubbles.cs",
        "Editor/Welcome/BubbleField.cs",
        "Editor/Workspace/EditorHotkeys.cs",
        "Editor/Workspace/PerformanceWindows.cs",
        "Editor/Workspace/WindowsFileIcons.cs",
    };

    private static bool IsEditorShell(string path) =>
        path.Equals("Language/KrlCodeEditor.cs", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("Editor/", StringComparison.OrdinalIgnoreCase) && !SharedEditorFiles.Contains(path);

    private static void AssertCleanSource(ZipArchive zip)
    {
        var paths = zip.Entries.Select(e => e.FullName).ToArray();
        // The player has no workspace reference. Shipping its consumers alone
        // is just as broken as including the editor library in the payload.
        Assert.DoesNotContain(paths, path =>
            path.StartsWith("src/KNE.Editor.", StringComparison.OrdinalIgnoreCase) ||
            (path.StartsWith("src/KNE/", StringComparison.OrdinalIgnoreCase) && IsEditorShell(path["src/KNE/".Length..])));
        foreach (string required in new[] { "LICENSE", "LICENSE-EXCEPTION", "src/global.json", "src/Directory.Build.props",
            "src/Directory.Packages.props", "src/KNE/BuildSource.targets", "src/KNE/KNE.csproj", "src/KNE/App.xaml",
            "src/KNE.Plugins.Contracts/KNE.Plugins.Contracts.csproj", "src/KNE.Plugins.Contracts/PluginDescriptor.cs",
            "src/KNE.Plugins.Sdk/KNE.Plugins.Sdk.csproj", "src/KNE.Plugins.Sdk/ExtensionManifest.cs",
            "src/KNE/Runtime/Plugins/ExtensionAdmission.cs", "src/KNE/Runtime/Plugins/ExtensionCatalog.cs",
            "src/KNE.Runtime.Presentation/KNE.Runtime.Presentation.csproj", "src/KNE.Runtime.Presentation/RuntimePresenter.cs",
            "src/KNE.Runtime.Ipc/KNE.Runtime.Ipc.csproj", "src/KNE.Runtime.Ipc/BoundedLineReader.cs",
            "src/KNE.Runtime.Ipc/WorkerClient.cs", "src/KNE.Runtime.Ipc/WorkerServer.cs",
            "src/KNE.Runtime.Ipc/WorkerProtocol.cs", "src/KNE/Runtime/Worker/WorkerProtocolTypes.cs",
            "src/KNE.Scripting.Lua/KNE.Scripting.Lua.csproj", "src/KNE.Scripting.Lua/LuaMachine.cs",
            "src/KNE.Scripting.Lua/LuaMachine.Execution.cs", "src/KNE.Scripting.Lua/SceneRuntimeLua.cs",
            "src/KNE.Scripting.Lua/LuaStoryExecutor.cs", "src/KNE.Scripting.Lua/LuaExecutionBudget.cs",
            "src/KNE.Persistence/KNE.Persistence.csproj", "src/KNE.Persistence/SlotCodec.cs",
            "src/KNE.Persistence/SlotStore.cs", "src/KNE.Persistence/PersistentGameStore.cs",
            "src/KNE.Runtime.Contracts/SessionStateRules.cs",
            "src/KNE.Runtime.Core/KNE.Runtime.Core.csproj", "src/KNE.Runtime.Core/StoryHistory.cs",
            "src/KNE.Runtime.Core/GameRollbackHistory.cs", "src/KNE.Runtime.Core/DialogueJournal.cs",
            "src/KNE.Runtime.Core/GameAutosavePolicy.cs", "src/KNE/Runtime/LuaRuntime.Execution.cs",
            "src/KNE.Runtime.Contracts/DialogueJournalRules.cs",
            "src/KNE.Runtime.Contracts/KNE.Runtime.Contracts.csproj",
            "src/KNE.Runtime.Contracts/StoryAction.cs", "src/KNE.Runtime.Contracts/FrameIdentity.cs",
            "src/KNE.Runtime.Contracts/DialogueJournalSnapshot.cs", "src/KNE.Runtime.Contracts/SessionValues.cs",
            "src/KNE.Runtime.Contracts/VisualState.cs", "src/KNE.Runtime.Contracts/RuntimeSnapshot.cs",
            "src/KNE.Runtime.Contracts/IRuntimeSession.cs",
            "src/KNE.Core/KNE.Core.csproj", "src/KNE.Core/PathSafety.cs",
            "src/KNE/Runtime/State/SessionAdapters.cs", "src/KNE/Runtime/State/SessionProjection.cs",
            "src/KNE/Player/PlayerSessions.cs",
            "src/KNE.Assets/KNE.Assets.csproj", "src/KNE.Assets/ResourcePaths.cs",
            "src/KNE.Projects/KNE.Projects.csproj", "src/KNE.Projects/ProjectConfiguration.cs",
            "src/KNE.Diagnostics/KNE.Diagnostics.csproj", "src/KNE.Diagnostics/StartupTiming.cs", "src/KNE.Diagnostics/RuntimeProfile.cs",
            "src/KNE.Scripting.Compiler/KNE.Scripting.Compiler.csproj", "src/KNE.Scripting.Compiler/ScriptCompiler.cs",
            "src/KNE.Scripting.Compiler/ScriptCompiler.FlowAnchors.cs", "src/KNE.Scripting.Compiler/SystemCallCompiler.cs",
            "src/KNE.Scripting.Compiler/VisualLuaCompiler.cs", "src/KNE.Scripting.Compiler/LuaCommentAnchors.cs",
            "src/KNE.Scripting.Compiler/VisualLuaDraft.cs",
            "src/KNE.Analysis/KNE.Analysis.csproj", "src/KNE.Analysis/AnalysisInput.cs", "src/KNE.Analysis/AnalysisRules.cs",
            "src/KNE.Analysis/LuaAnalysisSyntax.cs", "src/KNE.Analysis/SceneNavigationSource.cs",
            "src/KNE.Shaders.Compiler/KNE.Shaders.Compiler.csproj", "src/KNE.Shaders.Compiler/ShaderCompiler.cs",
            "src/KNE.Scripting.Graph/ChoiceRequest.cs",
            "src/KNE.Scripting.Graph/KNE.Scripting.Graph.csproj", "src/KNE.Scripting.Graph/ScriptEnums.cs",
            "src/KNE.Scripting.Graph/CommandCatalog.cs", "src/KNE.Scripting.Graph/CommandPorts.cs",
            "src/KNE.Scripting.Graph/GraphDocument.cs", "src/KNE.Scripting.Graph/GraphNode.cs",
            "src/KNE.Scripting.Graph/GraphNodeData.Validation.cs", "src/KNE/Language/Visual/VisualScript.Adapter.cs",
            "src/KNE.Scripting.Graph/CommandDefaults.cs", "src/KNE.Scripting.Graph/LuaCommands.cs",
            "src/KNE.Scripting.Syntax/KNE.Scripting.Syntax.csproj", "src/KNE.Scripting.Syntax/LuaSystemFunctions.cs",
            "src/KNE/Player/GameWindow.xaml.cs", "src/KNE/Resources/Strings.resx", "src/KNE/Resources/Strings.ru.resx",
            "src/KNE/Resources/KneLogo.png", "src/KNE/Resources/ProjectLicenses/MIT.txt" })
            Assert.Contains(required, paths);
        // A playtest-only editor must never leak its UI dependencies into Game.
#if KNE_LIDARA_EXPORT
        foreach (var required in new[] { "src/KNE.Plugins.Sdk.Lidara/LidaraViews.cs", "src/Lidara.UI/LICENSE", "src/Lidara.UI/Directory.Build.props",
            "src/Lidara.UI/Directory.Packages.props", "src/KNE.Graphics.Typography/Directory.Packages.props",
            "src/KNE.Graphics.Vulkan/Directory.Packages.props", "src/KNE.Graphics.Output/Shaders/Scene.frag.spv",
            "src/KNE.Player.Sdl/WindowPump.cs", "src/KNE.Player.Sdl/FrameTimer.cs",
            "src/KNE.Player.Sdl/VideoLoop.cs",
            "src/KNE.Graphics.Output/Shaders/Scene.vert.spv", "src/KNE/Player/Lidara/LidaraSurface.cs" })
            Assert.Contains(required, paths);
#else
        Assert.DoesNotContain(paths, path => path.StartsWith("src/KNE.Plugins.Sdk.Lidara/") || path.StartsWith("src/Lidara.UI/") || path.StartsWith("src/KNE.Graphics.")
            || path.StartsWith("src/KNE/Player/Lidara/") || path.StartsWith("src/KNE.Player.UI/")
            || path.StartsWith("src/KNE.Player.Sdl/")
            || path.StartsWith("src/KNE.UI.Adapter/") || path.StartsWith("src/KNE.Rendering/"));
#endif
        Assert.DoesNotContain(paths, path => path.StartsWith("src/tools/"));
        Assert.DoesNotContain(paths, path => path.StartsWith("src/KNE.Plugins.Sdk.Tests/"));
        Assert.DoesNotContain("src/KNE/Infrastructure/PathSafety.cs", paths);
        Assert.DoesNotContain("src/KNE/Projects/ProjectConfiguration.cs", paths);
        Assert.DoesNotContain("src/KNE/Runtime/Worker/StartupTiming.cs", paths);
        Assert.DoesNotContain("src/KNE/Infrastructure/Diagnostics/RuntimeProfile.cs", paths);
        foreach (string file in new[] { "LuaSource.cs", "LuaSyntax.cs", "LuaIndentation.cs", "InlineText.cs" })
        {
            Assert.Contains("src/KNE.Scripting.Syntax/" + file, paths);
            Assert.DoesNotContain("src/KNE/Language/" + file, paths);
        }

        // These files can exist during publication but never belong in the engine's source distribution.
        string[] excluded = ["bin", "obj", ".kne", "examples", "KNE.Tests", "PlayerContent", "saves", "game.ico",
            "kne-scenes.bin", "kne-game.zip", "KnePlayer.props", "kne-script-key.bin", "kne-player.json", "smoke.cs",
            "main.krl", "project.json", "private.json", "log.txt"];
        Assert.DoesNotContain(paths, path => path.Split('/').Intersect(excluded, StringComparer.OrdinalIgnoreCase).Any());
    }

    [Fact]
    public void EmbeddedPlayer_ContainsAllEngineSourcesAndNoGameData()
    {
        using var zip = new ZipArchive(OpenEditorSources());
        AssertCleanSource(zip);
        // Compare with the checkout independently of the packaging target's own index.
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "KNE.slnx"))) directory = directory.Parent;
        Assert.NotNull(directory);
        string root = Path.Combine(directory.FullName, "KNE");
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            string path = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (path.Split('/').Any(part => part is "bin" or "obj")) continue;
            if (IsEditorShell(path)) continue;
#if !KNE_LIDARA_EXPORT
            if (path.StartsWith("Player/Lidara/", StringComparison.Ordinal)) continue;
#endif
            if (Path.GetExtension(file) is ".cs" or ".xaml" or ".resx" || path.StartsWith("Resources/ProjectLicenses/"))
                Assert.True(zip.GetEntry("src/KNE/" + path) != null, path);
        }
    }

    [Theory]
    [InlineData("KNE.csproj", "src/KNE/KNE.csproj")]
    [InlineData("src/KNE/../escape", null)]
    [InlineData("src/KNE/NUL.cs", null)]
    [InlineData("src/KNE/first.cs", "FIRST.cs", @"src\KNE\FIRST.cs")]
    public void SourceArchive_RejectsFlatUnsafeOrConflictingEntriesBeforeExtraction(string name, string? expected, string? duplicate = null)
    {
        using var fixture = new TempProject();
        using var data = new MemoryStream();
        using (var zip = new ZipArchive(data, ZipArchiveMode.Create, true))
        {
            zip.CreateEntry(name);
            if (duplicate != null) zip.CreateEntry(duplicate);
        }
        data.Position = 0;
        using var read = new ZipArchive(data);
        string destination = Path.Combine(fixture.Root, "unpack");
        if (expected == null)
            Assert.Throws<ArgumentException>(() => GameBuildExporter.ExtractPlayerSource(read, destination, default));
        else
            Assert.Contains(expected, Assert.Throws<InvalidDataException>(() =>
                GameBuildExporter.ExtractPlayerSource(read, destination, default)).Message);
        Assert.False(Directory.Exists(destination));
    }

    [Fact]
    public async Task IncompleteArchive_PreservesOwnedBuildAndIdentifiesMissingInput()
    {
        using var fixture = new TempProject();
        var settings = new ProjectBuildSettings { GameId = Guid.NewGuid().ToString("N") };
        string output = Path.Combine(fixture.Root, "output");
        string previous = Directory.CreateDirectory(Path.Combine(output, "release-self_contained")).FullName;
        File.WriteAllText(Path.Combine(previous, ".kne-build.json"), System.Text.Json.JsonSerializer.Serialize(new { settings.GameId }));
        string sentinel = Path.Combine(previous, "previous.txt");
        File.WriteAllText(sentinel, "keep");

        using var data = new MemoryStream();
        using (var original = OpenEditorSources()) original.CopyTo(data);
        using (var archive = new ZipArchive(data, ZipArchiveMode.Update, true))
            archive.GetEntry("src/KNE/Runtime/Worker/ProcessGameSession.cs")!.Delete();
        var exporter = new GameBuildExporter(() => new MemoryStream(data.ToArray()));
        var project = await fixture.LoadAsync();
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => exporter.BuildAsync(project, settings, output));
        Assert.Contains("src/KNE/Runtime/Worker/ProcessGameSession.cs", error.Message);
        Assert.Equal("keep", File.ReadAllText(sentinel));
        Assert.Equal(previous, Assert.Single(Directory.GetDirectories(output)));
    }

    // Exercise the shipped targets on a disposable checkout. A is the real KNE
    // entry point. B and C only exist here and cannot leak into editor releases.
    private static string CreateGraph(TempProject fixture, bool registerC = true)
    {
        string root = Path.Combine(fixture.Root, "Исходники проекта");
        using var zip = new ZipArchive(OpenEditorSources());
        string entry = GameBuildExporter.ExtractPlayerSource(zip, root, default);
        string targets = Path.Combine(entry, "BuildSource.targets");
        var build = XDocument.Load(targets);
        var projects = build.Descendants("KnePlayerProject").First().Parent!;
        foreach (string name in registerC ? new[] { "B", "C" } : ["B"])
            projects.Add(new XElement("KnePlayerProject", new XAttribute("Include", $"$(MSBuildThisFileDirectory)../{name}/{name}.csproj")));
        build.Save(targets);

        string project = Path.Combine(entry, "KNE.csproj");
        var app = XDocument.Load(project);
        app.Root!.Add(XElement.Parse("""
            <ItemGroup>
              <ProjectReference Include="../B/B.csproj" Condition="'$(KnePlayerBuild)' == 'true' and '$(Configuration)' == 'Release' and '$(RuntimeIdentifier)' == 'win-x64'" />
              <ProjectReference Include="../EditorOnly/Missing.csproj" Condition="'$(KnePlayerBuild)' != 'true'" />
              <KnePlayerInput Include="OnlySingle.txt" Condition="'$(PublishSingleFile)' == 'true'" />
            </ItemGroup>
            """));
        app.Save(project);
        File.WriteAllText(Path.Combine(entry, "OnlySingle.txt"), "single file");
        File.WriteAllText(Path.Combine(entry, "Shared.cs"), "internal class A { public string Value => B.Value; }");
        string b = Directory.CreateDirectory(Path.Combine(root, "src", "B")).FullName;
        string c = Directory.CreateDirectory(Path.Combine(root, "src", "C")).FullName;
        File.WriteAllText(Path.Combine(b, "B.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <Import Project="Shared.props" />
              <ItemGroup>
                <KnePlayerInput Include="Shared.props" />
                <ProjectReference Include="../C/C.csproj" Condition="'$(KnePlayerBuild)' == 'true'" />
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(b, "Shared.props"), "<Project><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(b, "Shared.cs"), "public class B { public static string Value => C.Value; }");
        File.WriteAllText(Path.Combine(c, "C.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
              <ItemGroup><EmbeddedResource Include="message.txt" /></ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(c, "Shared.cs"), """
            #if KNE_PLAYER
            #error KNE_PLAYER leaked to a library
            #endif
            public class C { public static string Value => "C"; }
            """);
        File.WriteAllText(Path.Combine(c, "message.txt"), "asset");
        File.WriteAllText(Path.Combine(c, "private.user"), "local");
        return entry;
    }

    private static Task PackGraph(string entry, CancellationToken token) =>
        GameBuildExporter.RunToolAsync("dotnet", ["msbuild", "KNE.csproj", "-t:CreateKneBuildSource", "-p:Configuration=Release", "-v:q"], entry, null, token);

    [Theory]
    [InlineData("missing", "C.csproj")]
    [InlineData("conflict", "Conflicting source paths")]
    [InlineData("outside", "Source outside project")]
    public async Task PlayerGraph_FailsBeforePublishingInvalidInputs(string fault, string message)
    {
        using var fixture = new TempProject();
        string entry = CreateGraph(fixture, fault != "missing");
        if (fault != "missing")
        {
            string file = Path.Combine(entry, "..", "B", "B.csproj");
            var project = XDocument.Load(file);
            project.Root!.Add(new XElement("ItemGroup", new XElement("KnePlayerInput",
                new XAttribute("Include", fault == "conflict" ? "./Shared.cs" : "../../../outside.cs"))));
            project.Save(file);
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        Assert.Contains(message, (await Assert.ThrowsAsync<IOException>(() => PackGraph(entry, timeout.Token))).Message);
    }

    [Fact]
    public async Task PlayerGraph_PreservesTransitiveReferencesAndUpdatesInventory()
    {
        using var fixture = new TempProject();
        string entry = CreateGraph(fixture);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        await PackGraph(entry, timeout.Token);
        string path = Assert.Single(Directory.GetFiles(Path.Combine(entry, "obj"), "kne-build-source.zip", SearchOption.AllDirectories));
        using (var archive = ZipFile.OpenRead(path))
        {
            foreach (string name in new[] { "KNE", "B", "C" })
                Assert.NotNull(archive.GetEntry($"src/{name}/Shared.cs"));
            Assert.NotNull(archive.GetEntry("src/B/Shared.props"));
            Assert.NotNull(archive.GetEntry("src/C/message.txt"));
            Assert.NotNull(archive.GetEntry("src/KNE/OnlySingle.txt"));
            Assert.Null(archive.GetEntry("src/C/private.user"));
        }
        string temporary = Path.Combine(entry, "../C/Transient.cs");
        File.WriteAllText(temporary, "class Transient {}");
        await PackGraph(entry, timeout.Token);
        using (var added = ZipFile.OpenRead(path)) Assert.NotNull(added.GetEntry("src/C/Transient.cs"));
        File.Delete(temporary);
        await PackGraph(entry, timeout.Token);
        using var removed = ZipFile.OpenRead(path);
        Assert.Null(removed.GetEntry("src/C/Transient.cs"));
    }

    [ExportSmokeTheory]
    [InlineData("framework_dependent")]
    public async Task Publish_PlayerGraph_RunsWithoutSourceTree(string mode)
    {
        using var fixture = new TempProject();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        string entry = CreateGraph(fixture);
        await PackGraph(entry, timeout.Token);
        string archive = Assert.Single(Directory.GetFiles(Path.Combine(entry, "obj"), "kne-build-source.zip", SearchOption.AllDirectories));
        byte[] source = File.ReadAllBytes(archive);
        // Remove the synthetic checkout so a dangling reference cannot silently
        // succeed by resolving to the original B or C during publish.
        Directory.Delete(PathSafety.EnsureInside(fixture.Root, Path.Combine(fixture.Root, "Исходники проекта")), true);
        fixture.Write("game/scenes/main.krl", "function main()\n d(nil, 'graph-ready')\nend");
        var settings = new ProjectBuildSettings { GameId = Guid.NewGuid().ToString("N"), ReleaseMode = mode };
        var exporter = new GameBuildExporter(() => new MemoryStream(source, writable: false));
        var result = await exporter.BuildAsync(await fixture.LoadAsync(), settings, Path.Combine(fixture.Root, "Готовый проект"), token: timeout.Token);
        string game = Path.GetDirectoryName(result.Executable)!;
        foreach (string name in new[] { "Game", "B", "C" })
            Assert.Equal(name, System.Reflection.AssemblyName.GetAssemblyName(Path.Combine(game, name + ".dll")).Name);
        var log = new List<string>();
        await GameBuildExporter.RunToolAsync(result.Executable, ["--verify-player"], game, log.Add, timeout.Token);
        Assert.Contains(log, line => line.Contains("graph-ready", StringComparison.Ordinal));
    }
}
