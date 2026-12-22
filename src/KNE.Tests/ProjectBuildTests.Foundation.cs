// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using Xunit;

namespace KNE.Tests;

public sealed partial class ProjectBuildTests
{
    private static string ExtractLibrary(TempProject fixture, string module)
    {
        using var zip = new ZipArchive(OpenEditorSources());
        string root = Path.Combine(fixture.Root, "Библиотека");
        GameBuildExporter.ExtractPlayerSource(zip, root, default);
        return Path.Combine(root, "src", module);
    }

    [Theory]
    [InlineData("KNE.Scripting.Lua", "ProjectReference", "../KNE/KNE.csproj")]
    [InlineData("KNE.Scripting.Lua", "ProjectReference", "../KNE.Scripting.Graph/KNE.Scripting.Graph.csproj")]
    [InlineData("KNE.Scripting.Lua", "ProjectReference", "../KNE.Scripting.Syntax/KNE.Scripting.Syntax.csproj")]
    [InlineData("KNE.Scripting.Lua", "ProjectReference", "../KNE.Runtime.Ipc/KNE.Runtime.Ipc.csproj")]
    [InlineData("KNE.Scripting.Lua", "ReferencePathWithRefAssemblies", "NLua.dll")]
    [InlineData("KNE.Scripting.Lua", "ReferencePathWithRefAssemblies", "KeraLua.dll")]
    [InlineData("KNE.Scripting.Lua", "ProjectReference", "../Other/KNE.Runtime.Contracts.csproj")]
    [InlineData("KNE.Scripting.Lua", "FrameworkReference", "Microsoft.WindowsDesktop.App.WPF")]
    [InlineData("KNE.Scripting.Lua", "PackageReference", "KeraLua")]
    [InlineData("KNE.Scripting.Lua", "PackageReference", "Microsoft.Extensions.DependencyInjection")]
    [InlineData("KNE.Scripting.Lua", "ReferencePathWithRefAssemblies", "KNE.Runtime.Contracts.dll")]
    [InlineData("KNE.Persistence", "ProjectReference", "../KNE/KNE.csproj")]
    [InlineData("KNE.Persistence", "ProjectReference", "../KNE.Scripting.Graph/KNE.Scripting.Graph.csproj")]
    [InlineData("KNE.Persistence", "ProjectReference", "../KNE.Runtime.Core/KNE.Runtime.Core.csproj")]
    [InlineData("KNE.Persistence", "ProjectReference", "../KNE.Scripting.Lua/KNE.Scripting.Lua.csproj")]
    [InlineData("KNE.Persistence", "ProjectReference", "../Other/KNE.Core.csproj")]
    [InlineData("KNE.Persistence", "ProjectReference", "../Other/KNE.Projects.csproj")]
    [InlineData("KNE.Persistence", "FrameworkReference", "Microsoft.WindowsDesktop.App.WPF")]
    [InlineData("KNE.Persistence", "PackageReference", "NLua")]
    [InlineData("KNE.Persistence", "PackageReference", "Microsoft.Extensions.DependencyInjection")]
    [InlineData("KNE.Persistence", "ReferencePathWithRefAssemblies", "KNE.Runtime.Contracts.dll")]
    [InlineData("KNE.Persistence", "ReferencePathWithRefAssemblies", "KNE.Core.dll")]
    [InlineData("KNE.Persistence", "ReferencePathWithRefAssemblies", "KNE.Projects.dll")]
    [InlineData("KNE.Plugins.Contracts", "ProjectReference", "../KNE/KNE.csproj")]
    [InlineData("KNE.Plugins.Contracts", "ProjectReference", "../KNE.Core/KNE.Core.csproj")]
    [InlineData("KNE.Plugins.Contracts", "FrameworkReference", "Microsoft.WindowsDesktop.App.WPF")]
    [InlineData("KNE.Plugins.Contracts", "PackageReference", "NLua")]
    [InlineData("KNE.Plugins.Contracts", "PackageReference", "Microsoft.CodeAnalysis.CSharp")]
    [InlineData("KNE.Plugins.Contracts", "PackageReference", "Veldrid")]
    [InlineData("KNE.Plugins.Contracts", "PackageReference", "Microsoft.Extensions.DependencyInjection")]
    [InlineData("KNE.Plugins.Contracts", "ReferencePathWithRefAssemblies", "KNE.Plugins.Contracts.dll")]
    [InlineData("KNE.Runtime.Presentation", "ProjectReference", "../KNE/KNE.csproj")]
    [InlineData("KNE.Runtime.Presentation", "ProjectReference", "../KNE.Runtime.Core/KNE.Runtime.Core.csproj")]
    [InlineData("KNE.Runtime.Presentation", "ProjectReference", "../KNE.Runtime.Ipc/KNE.Runtime.Ipc.csproj")]
    [InlineData("KNE.Runtime.Presentation", "ProjectReference", "../KNE.Scripting.Graph/KNE.Scripting.Graph.csproj")]
    [InlineData("KNE.Runtime.Presentation", "ProjectReference", "../Other/KNE.Runtime.Contracts.csproj")]
    [InlineData("KNE.Runtime.Presentation", "FrameworkReference", "Microsoft.WindowsDesktop.App.WPF")]
    [InlineData("KNE.Runtime.Presentation", "PackageReference", "Microsoft.CodeAnalysis.CSharp")]
    [InlineData("KNE.Runtime.Presentation", "PackageReference", "NLua")]
    [InlineData("KNE.Runtime.Presentation", "PackageReference", "Veldrid")]
    [InlineData("KNE.Runtime.Presentation", "PackageReference", "Microsoft.Extensions.DependencyInjection")]
    [InlineData("KNE.Runtime.Presentation", "ReferencePathWithRefAssemblies", "KNE.Runtime.Contracts.dll")]
    [InlineData("KNE.Runtime.Ipc", "ProjectReference", "../KNE/KNE.csproj")]
    [InlineData("KNE.Runtime.Ipc", "ProjectReference", "../KNE.Scripting.Graph/KNE.Scripting.Graph.csproj")]
    [InlineData("KNE.Runtime.Ipc", "ProjectReference", "../KNE.Scripting.Syntax/KNE.Scripting.Syntax.csproj")]
    [InlineData("KNE.Runtime.Ipc", "ProjectReference", "../KNE.Runtime.Core/KNE.Runtime.Core.csproj")]
    [InlineData("KNE.Runtime.Ipc", "ProjectReference", "../KNE.Scripting.Lua/KNE.Scripting.Lua.csproj")]
    [InlineData("KNE.Runtime.Ipc", "ProjectReference", "../Other/KNE.Runtime.Contracts.csproj")]
    [InlineData("KNE.Runtime.Ipc", "FrameworkReference", "Microsoft.WindowsDesktop.App.WPF")]
    [InlineData("KNE.Runtime.Ipc", "PackageReference", "NLua")]
    [InlineData("KNE.Runtime.Ipc", "PackageReference", "Microsoft.Extensions.DependencyInjection")]
    [InlineData("KNE.Runtime.Ipc", "ReferencePathWithRefAssemblies", "KNE.Runtime.Contracts.dll")]
    [InlineData("KNE.Runtime.Core", "ProjectReference", "../KNE/KNE.csproj")]
    [InlineData("KNE.Runtime.Core", "ProjectReference", "../KNE.Scripting.Graph/KNE.Scripting.Graph.csproj")]
    [InlineData("KNE.Runtime.Core", "ProjectReference", "../KNE.Scripting.Syntax/KNE.Scripting.Syntax.csproj")]
    [InlineData("KNE.Runtime.Core", "ProjectReference", "../KNE.Runtime.Ipc/KNE.Runtime.Ipc.csproj")]
    [InlineData("KNE.Runtime.Core", "ProjectReference", "../KNE.Scripting.Lua/KNE.Scripting.Lua.csproj")]
    [InlineData("KNE.Runtime.Core", "ProjectReference", "../Other/KNE.Runtime.Contracts.csproj")]
    [InlineData("KNE.Runtime.Core", "FrameworkReference", "Microsoft.WindowsDesktop.App.WPF")]
    [InlineData("KNE.Runtime.Core", "PackageReference", "NLua")]
    [InlineData("KNE.Runtime.Core", "PackageReference", "Microsoft.Extensions.DependencyInjection")]
    [InlineData("KNE.Runtime.Core", "ReferencePathWithRefAssemblies", "KNE.Runtime.Contracts.dll")]
    [InlineData("KNE.Runtime.Contracts", "ProjectReference", "../KNE/KNE.csproj")]
    [InlineData("KNE.Runtime.Contracts", "ProjectReference", "../Other/KNE.Scripting.Graph.csproj")]
    [InlineData("KNE.Runtime.Contracts", "ProjectReference", "../KNE.Scripting.Syntax/KNE.Scripting.Syntax.csproj")]
    [InlineData("KNE.Runtime.Contracts", "ReferencePathWithRefAssemblies", "KNE.Scripting.Graph.dll")]
    [InlineData("KNE.Runtime.Contracts", "PackageReference", "NLua")]
    [InlineData("KNE.Runtime.Contracts", "PackageReference", "Microsoft.Extensions.DependencyInjection")]
    [InlineData("KNE.Runtime.Contracts", "FrameworkReference", "Microsoft.WindowsDesktop.App.WPF")]
    [InlineData("KNE.Runtime.Contracts", "ReferencePathWithRefAssemblies", "KNE.Core.dll")]
    [InlineData("KNE.Core", "ProjectReference", "../KNE/KNE.csproj")]
    [InlineData("KNE.Assets", "ProjectReference", "../KNE/KNE.csproj")]
    [InlineData("KNE.Assets", "ProjectReference", "../Other/KNE.Core.csproj")]
    [InlineData("KNE.Diagnostics", "ProjectReference", "../KNE/KNE.csproj")]
    [InlineData("KNE.Projects", "ProjectReference", "../KNE/KNE.csproj")]
    [InlineData("KNE.Scripting.Syntax", "ProjectReference", "../KNE/KNE.csproj")]
    [InlineData("KNE.Core", "PackageReference", "NLua")]
    [InlineData("KNE.Core", "PackageReference", "Microsoft.Extensions.DependencyInjection")]
    [InlineData("KNE.Assets", "PackageReference", "Microsoft.Extensions.DependencyInjection")]
    [InlineData("KNE.Diagnostics", "PackageReference", "Microsoft.Extensions.DependencyInjection")]
    [InlineData("KNE.Projects", "PackageReference", "Microsoft.Extensions.DependencyInjection")]
    [InlineData("KNE.Scripting.Syntax", "PackageReference", "Microsoft.Extensions.DependencyInjection")]
    [InlineData("KNE.Assets", "PackageReference", "NLua")]
    [InlineData("KNE.Diagnostics", "PackageReference", "NLua")]
    [InlineData("KNE.Projects", "PackageReference", "NLua")]
    [InlineData("KNE.Scripting.Syntax", "PackageReference", "NLua")]
    [InlineData("KNE.Core", "FrameworkReference", "Microsoft.WindowsDesktop.App.WPF")]
    [InlineData("KNE.Assets", "FrameworkReference", "Microsoft.WindowsDesktop.App.WPF")]
    [InlineData("KNE.Diagnostics", "FrameworkReference", "Microsoft.WindowsDesktop.App.WPF")]
    [InlineData("KNE.Projects", "FrameworkReference", "Microsoft.WindowsDesktop.App.WPF")]
    [InlineData("KNE.Scripting.Syntax", "FrameworkReference", "Microsoft.WindowsDesktop.App.WPF")]
    [InlineData("KNE.Core", "ReferencePathWithRefAssemblies", "Transitive.dll")]
    [InlineData("KNE.Assets", "ReferencePathWithRefAssemblies", "Transitive.dll")]
    [InlineData("KNE.Assets", "ReferencePathWithRefAssemblies", "KNE.Core.dll")]
    [InlineData("KNE.Diagnostics", "ReferencePathWithRefAssemblies", "Transitive.dll")]
    [InlineData("KNE.Projects", "ReferencePathWithRefAssemblies", "Transitive.dll")]
    [InlineData("KNE.Analysis", "ProjectReference", "../KNE/KNE.csproj")]
    [InlineData("KNE.Analysis", "ProjectReference", "../KNE.Projects/KNE.Projects.csproj")]
    [InlineData("KNE.Analysis", "ProjectReference", "../KNE.Assets/KNE.Assets.csproj")]
    [InlineData("KNE.Analysis", "ProjectReference", "../KNE.Shaders.Compiler/KNE.Shaders.Compiler.csproj")]
    [InlineData("KNE.Analysis", "ProjectReference", "../KNE.Scripting.Compiler/KNE.Scripting.Compiler.csproj")]
    [InlineData("KNE.Analysis", "ProjectReference", "../Other/KNE.Scripting.Graph.csproj")]
    [InlineData("KNE.Analysis", "PackageReference", "NLua")]
    [InlineData("KNE.Analysis", "FrameworkReference", "Microsoft.WindowsDesktop.App.WPF")]
    [InlineData("KNE.Analysis", "ReferencePathWithRefAssemblies", "KNE.Scripting.Graph.dll")]
    [InlineData("KNE.Scripting.Graph", "ProjectReference", "../KNE.Analysis/KNE.Analysis.csproj")]
    [InlineData("KNE.Scripting.Compiler", "ProjectReference", "../KNE.Analysis/KNE.Analysis.csproj")]
    [InlineData("KNE.Shaders.Compiler", "ProjectReference", "../Other/KNE.Scripting.Graph.csproj")]
    [InlineData("KNE.Shaders.Compiler", "ProjectReference", "../KNE.Scripting.Syntax/KNE.Scripting.Syntax.csproj")]
    [InlineData("KNE.Shaders.Compiler", "ProjectReference", "../KNE.Scripting.Compiler/KNE.Scripting.Compiler.csproj")]
    [InlineData("KNE.Shaders.Compiler", "ProjectReference", "../KNE/KNE.csproj")]
    [InlineData("KNE.Shaders.Compiler", "PackageReference", "Microsoft.Extensions.DependencyInjection")]
    [InlineData("KNE.Shaders.Compiler", "PackageReference", "Veldrid.SPIRV")]
    [InlineData("KNE.Shaders.Compiler", "FrameworkReference", "Microsoft.WindowsDesktop.App.WPF")]
    [InlineData("KNE.Shaders.Compiler", "ReferencePathWithRefAssemblies", "KNE.Scripting.Graph.dll")]
    [InlineData("KNE.Scripting.Graph", "ProjectReference", "../KNE.Shaders.Compiler/KNE.Shaders.Compiler.csproj")]
    [InlineData("KNE.Scripting.Compiler", "ProjectReference", "../Other/KNE.Scripting.Graph.csproj")]
    [InlineData("KNE.Scripting.Compiler", "ProjectReference", "../Other/KNE.Scripting.Syntax.csproj")]
    [InlineData("KNE.Scripting.Compiler", "ProjectReference", "../KNE/KNE.csproj")]
    [InlineData("KNE.Scripting.Compiler", "PackageReference", "NLua")]
    [InlineData("KNE.Scripting.Compiler", "FrameworkReference", "Microsoft.WindowsDesktop.App.WPF")]
    [InlineData("KNE.Scripting.Compiler", "ReferencePathWithRefAssemblies", "KNE.Scripting.Graph.dll")]
    [InlineData("KNE.Scripting.Graph", "ProjectReference", "../Other/KNE.Scripting.Syntax.csproj")]
    [InlineData("KNE.Scripting.Graph", "ProjectReference", "../KNE/KNE.csproj")]
    [InlineData("KNE.Scripting.Graph", "ProjectReference", "../KNE.Scripting.Compiler/KNE.Scripting.Compiler.csproj")]
    [InlineData("KNE.Scripting.Graph", "PackageReference", "Microsoft.Extensions.DependencyInjection")]
    [InlineData("KNE.Scripting.Graph", "PackageReference", "NLua")]
    [InlineData("KNE.Scripting.Graph", "FrameworkReference", "Microsoft.WindowsDesktop.App.WPF")]
    [InlineData("KNE.Scripting.Graph", "ReferencePathWithRefAssemblies", "KNE.Scripting.Syntax.dll")]
    [InlineData("KNE.Scripting.Syntax", "ReferencePathWithRefAssemblies", "Transitive.dll")]
    public async Task Foundation_RejectsForbiddenDependencies(string module, string item, string value)
    {
        using var fixture = new TempProject();
        string directory = ExtractLibrary(fixture, module);
        string file = Path.Combine(directory, module + ".csproj");
        var project = XDocument.Load(file);
        project.Root!.Add(new XElement("ItemGroup", new XElement(item, new XAttribute("Include", value))));
        project.Save(file);

        // Query the actual guard without restoring a forbidden package or
        // asking MSBuild to resolve an intentionally cyclic project reference.
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var error = await Assert.ThrowsAsync<IOException>(() => GameBuildExporter.RunToolAsync("dotnet",
            ["msbuild", module + ".csproj", "-t:CheckKneFoundationDependencies", "-nr:false", "-v:q"], directory, null, timeout.Token));
        Assert.Contains("KNE1202", error.Message);
        Assert.Contains(Path.GetFileName(value), error.Message);
    }

    [Theory]
    [InlineData("KNE.Runtime.Presentation")]
    [InlineData("KNE.Plugins.Contracts")]
    public async Task Foundation_RejectsDesktopTarget(string module)
    {
        using var fixture = new TempProject();
        string directory = ExtractLibrary(fixture, module);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var error = await Assert.ThrowsAsync<IOException>(() => GameBuildExporter.RunToolAsync("dotnet",
            ["msbuild", module + ".csproj", "-t:CheckKneFoundationDependencies",
                "-p:TargetFramework=net11.0-windows", "-nr:false", "-v:q"], directory, null, timeout.Token));
        Assert.Contains("KNE1201", error.Message);
    }

    [Theory]
    [InlineData("KNE.Scripting.Lua")]
    [InlineData("KNE.Persistence")]
    [InlineData("KNE.Runtime.Presentation")]
    [InlineData("KNE.Plugins.Contracts")]
    [InlineData("KNE.Runtime.Ipc")]
    [InlineData("KNE.Runtime.Core")]
    [InlineData("KNE.Runtime.Contracts")]
    [InlineData("KNE.Core")]
    [InlineData("KNE.Assets")]
    [InlineData("KNE.Diagnostics")]
    [InlineData("KNE.Projects")]
    [InlineData("KNE.Scripting.Compiler")]
    [InlineData("KNE.Analysis")]
    [InlineData("KNE.Shaders.Compiler")]
    [InlineData("KNE.Scripting.Graph")]
    [InlineData("KNE.Scripting.Syntax")]
    public async Task Foundation_ConsoleConsumerRunsWithoutDesktopFramework(string module)
    {
        using var fixture = new TempProject();
        string directory = ExtractLibrary(fixture, module);
        string consumer = Directory.CreateDirectory(Path.Combine(directory, "..", "Consumer")).FullName;
        if (module == "KNE.Plugins.Contracts")
        {
            // Pass only the serialized values produced by the real v1 reader.
            using var copy = new Compatibility.CompatibilityProject("E");
            var policy = new PluginPreflight(PluginRole.Editor, true, false, false, []);
            var view = PluginMetadata.InspectProject(copy.Root, Path.Combine(copy.Root, "plugins/ui.kneplugin.json"),
                policy, PluginShell.LegacyWpf);
            Assert.Equal(PluginAccess.Allowed, view.Access);
            File.WriteAllText(Path.Combine(consumer, "plugin.json"), System.Text.Json.JsonSerializer.Serialize(view.Descriptor));
        }
        if (module == "KNE.Runtime.Presentation")
        {
            foreach (string route in new[] { "A", "B" })
                File.Copy(Path.Combine(Phase3.SessionTrace.DirectoryPath, "Baseline", route + ".json"),
                    Path.Combine(consumer, "worker-" + route + ".json"));
            foreach (string file in new[] { "A.json", "B.json", "timer.json", "PresentationReceiver.cs" })
                File.WriteAllText(Path.Combine(consumer, file), Phase4.ShellTrace.Read(file));
        }
        if (module == "KNE.Scripting.Lua")
        {
            // Freeze real Lua, KRL and compiled graph chunks before crossing
            // into a process which has neither the editor nor its compilers.
            using var copy = new Compatibility.CompatibilityProject("B");
            var program = new ProjectProgramSource(await copy.LoadAsync(), null, false, false, false).Prepare();
            var chunks = program.Initialization.Concat(program.Functions.Select(f => f.Path))
                .Append(program.EntryPath).Distinct().ToDictionary(path => path, program.Source.SceneCode);
            File.WriteAllText(Path.Combine(consumer, "program.json"), System.Text.Json.JsonSerializer.Serialize(new
            {
                program.Functions, program.Initialization, program.EntryPath, Chunks = chunks,
                Entry = program.Source.EntryFunction(program.EntryPath, false)
            }));
        }
        if (module is "KNE.Persistence" or "KNE.Runtime.Contracts")
        {
            File.WriteAllText(Path.Combine(consumer, "quick.json"), Compatibility.CompatibilityProject.Baseline("quick.json"));
            using var source = typeof(ProjectBuildTests).Assembly.GetManifestResourceStream("DeterministicSession.cs")!;
            using var file = File.Create(Path.Combine(consumer, "DeterministicSession.cs"));
            source.CopyTo(file);
        }
        if (module == "KNE.Shaders.Compiler")
        {
            using var copy = new Compatibility.CompatibilityProject("C");
            File.Copy(Path.Combine(copy.Root, "game", "negative.kneshader"), Path.Combine(consumer, "negative.kneshader"));
            File.WriteAllText(Path.Combine(consumer, "nested.kneshader"), Phase2.GraphBaselineTests.Input("nested.kneshader"));
            File.Copy(Path.Combine(Phase2.GraphBaselineTests.DirectoryPath, "Expected", "nested.glsl"), Path.Combine(consumer, "nested.glsl"));
        }
        File.WriteAllText(Path.Combine(consumer, "Consumer.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <OutputType>Exe</OutputType>
              </PropertyGroup>
              <ItemGroup><ProjectReference Include="../{module}/{module}.csproj" /></ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(consumer, "Program.cs"), module switch
        {
            "KNE.Plugins.Contracts" => Phase4.ShellTrace.Read("PluginConsole.cs.txt"),
            "KNE.Runtime.Presentation" => Phase4.ShellTrace.Read("PresentationConsole.cs.txt"),
            "KNE.Runtime.Ipc" => """
            using KNE;
            using static KNE.WorkerProtocol<string, string, string, string, string>;
            var request = new WorkerRequest(7, "start", EditorSource: "Черновик");
            if (DecodeRequest(EncodeRequest(request)) != request) throw new InvalidDataException();
            var response = new WorkerMessage("result", 7, Snapshot: "Мира");
            if (DecodeMessage(EncodeMessage(response)) != response) throw new InvalidDataException();
            Console.WriteLine(typeof(WorkerRequest).Assembly.GetName().Name);
            """,
            "KNE.Scripting.Lua" => Phase3.LuaMachineTests.Consumer,
            "KNE.Assets" => """
            using KNE;
            string root = Environment.CurrentDirectory;
            File.WriteAllBytes("voice.M4A", []);
            if (ResourcePaths.Resolve(root, "voice.M4A", audio: true) != Path.Combine(root, "voice.M4A"))
                throw new InvalidOperationException();
            Console.WriteLine(typeof(ResourcePaths).Assembly.GetName().Name);
            """,
            "KNE.Persistence" => """
            using KNE;
            using System.Text.Json;

            var point = SlotCodec.Portable.Decode(File.ReadAllText("quick.json"));
            var directory = Path.GetFullPath("saves");
            var slots = new SlotStore<SessionCheckpoint>(Environment.CurrentDirectory, directory, SlotCodec.Portable);
            await slots.SaveAsync("quick", point);
            var saved = await slots.LoadAsync("quick");
            var data = new PersistentGameStore(directory);
            data.RecordLaunch();
            data.Set("name", JsonSerializer.SerializeToElement("Мира"));
            if (data.LaunchCount != 1 || data.Get("name").GetString() != "Мира" ||
                saved.Frame.Text != "Lua:2:Мира" || saved.Rollback?.Length != 1 ||
                (await slots.ListAsync()).Single().Damaged) throw new InvalidDataException();
            if (typeof(PersistentGameStore).Assembly.GetReferencedAssemblies().Any(r =>
                !r.Name!.StartsWith("System.", StringComparison.Ordinal) &&
                r.Name is not ("KNE.Core" or "KNE.Runtime.Contracts" or "KNE.Projects")))
                throw new InvalidDataException();
            Console.WriteLine(typeof(PersistentGameStore).Assembly.GetName().Name);
            """,
            "KNE.Runtime.Core" => """
            using KNE;
            using System.Text.Json;

            var program = new StoryProgram([new("main", "scene.lua", 1)], [], "scene.lua", null,
                "", false, false, "example", new Sources());
            if (program.Source.SceneCode(program.EntryPath) != "function main() end" ||
                program.Source.ResolveFrame(program.EntryPath, 1)?.BlockId != "start")
                throw new InvalidDataException();
            var history = new StoryHistory(new Executor());
            history.Start();
            history.Execute("choose", 1);
            var steps = history.Snapshot();
            history.Replay(steps, [], "1", null, () => { });
            if (history.Count != 1 || steps[0].ExpectedFrame != "start") throw new InvalidDataException();
            var journal = new DialogueJournal();
            journal.Record("", "answer", true);
            if (!journal.Snapshot.Entries.Single().Choice) throw new InvalidDataException();
            if (typeof(StoryHistory).Assembly.GetReferencedAssemblies().Any(r =>
                !r.Name!.StartsWith("System.", StringComparison.Ordinal) && r.Name != "KNE.Runtime.Contracts"))
                throw new InvalidDataException();
            Console.WriteLine(typeof(StoryHistory).Assembly.GetName().Name);

            sealed class Sources : IStoryProgramSource
            {
                public IEnumerable<string> OpeningScenes() => ["scene.lua"];
                public string PreMenuPath() => throw new NotSupportedException();
                public string EntryFunction(string path, bool preMenu) => "main";
                public string ChunkPath(string path) => path;
                public string SceneCode(string path) => "function main() end";
                public string SubsystemCode(string path) => throw new NotSupportedException();
                public FrameIdentity? ResolveFrame(string? file, int? line, string? node = null, int? functionLine = null, string? key = null)
                    => new("scene", 1, 1, "start");
            }

            sealed class Executor : IStoryExecutor
            {
                public bool TimedOut => false;
                public string FrameSignature { get; private set; } = "";
                public void Start() => FrameSignature = "start";
                public bool Execute(StoryAction action, StoryExecutionMode mode, PluginInput? input)
                {
                    FrameSignature = action.Option.ToString();
                    return false;
                }
                public SystemReplayEntry CallSystem(string op, JsonElement arguments) => throw new NotSupportedException();
            }
            """,
            "KNE.Runtime.Contracts" => """
            using KNE;
            using System.Text.Json;
            await using IRuntimeSession session = new KNE.Tests.Phase3.DeterministicSession();
            await session.ExecuteAsync(new SessionCommand.Start());
            var first = session.Snapshot;
            var saved = await session.GetCheckpointAsync();
            await session.ExecuteAsync(new SessionCommand.Advance());
            if (first.Story.Text != "First" || session.Snapshot.Story.Text != "Next") throw new InvalidDataException();
            await session.RestoreAsync(saved);
            if (session.Snapshot.Story.Character?.Name != "Mira" || session.Snapshot.Story != first.Story)
                throw new InvalidDataException();
            // Bind the original v1 objects without loading either host.
            using var slot = JsonDocument.Parse(File.ReadAllText("quick.json"));
            var input = slot.RootElement.GetProperty("History")[2];
            var position = slot.RootElement.GetProperty("Frame").GetProperty("Identity");
            var action = input.Deserialize<StoryAction>()!;
            var frame = position.Deserialize<FrameIdentity>()!;
            if (action.Kind != "input" || action.Command != "Мира" || action.Option != 0 || action.Cancel ||
                frame != new FrameIdentity("GAME/SCENES/MAIN.KRL::main", 10, 13, "code-5F1945060C675172CFBB") ||
                !JsonElement.DeepEquals(input, JsonSerializer.SerializeToElement(action)) ||
                !JsonElement.DeepEquals(position, JsonSerializer.SerializeToElement(frame)))
                throw new InvalidDataException();
            Console.WriteLine(typeof(StoryAction).Assembly.GetName().Name);
            """,
            "KNE.Core" => """
            using KNE;
            var root = PathSafety.NormalizeDirectory(Environment.CurrentDirectory);
            PathSafety.ValidateFileName("scene.krl");
            if (PathSafety.ResolveRelative(root, "scene.krl") != Path.Combine(root, "scene.krl"))
                throw new InvalidOperationException();
            Console.WriteLine(typeof(PathSafety).Assembly.GetName().Name);
            """,
            "KNE.Diagnostics" => """
            using KNE;
            StartupTiming? sample = null;
            using (new StartupTrace(value => sample = value).Stage("load")) { }
            if (sample?.Name != "load" || RuntimeProfile.Enabled)
                throw new InvalidOperationException();

            // Warm up the provider before measuring. No listeners are attached in this process.
            Measure();
            long start = GC.GetAllocatedBytesForCurrentThread();
            Measure();
            if (GC.GetAllocatedBytesForCurrentThread() != start)
                throw new InvalidOperationException("Disabled profiling allocated memory.");
            Console.WriteLine(typeof(RuntimeProfile).Assembly.GetName().Name);

            static void Measure()
            {
                for (int i = 0; i < 10_000; i++)
                {
                    using var stage = RuntimeProfile.Measure("worker.request", requestId: i);
                    using var message = RuntimeProfile.MeasureMessage("result", i, "текст");
                    RuntimeProfile.RecordResource("frame", "test", 42);
                    RuntimeProfile.RecordElapsed("render", "test", 0);
                    RuntimeProfile.RecordPosition(i, "scene.krl", 1, "");
                }
            }
            """,
            "KNE.Projects" => """
            using KNE;
            using System.Text.Json;
            var options = ProjectConfiguration.JsonOptions;
            var json = JsonSerializer.Serialize(new ProjectConfiguration
            {
                Metadata = new() { Name = "Standalone" },
                EntryPoints = new() { MainScene = "start.krl" }
            }, options);
            var config = JsonSerializer.Deserialize<ProjectConfiguration>(json, options)!;
            if (config.DisplayName("") != "Standalone" || config.EntryPoints?.MainScene != "start.krl")
                throw new InvalidOperationException();
            Console.WriteLine(typeof(ProjectConfiguration).Assembly.GetName().Name);
            """,
            "KNE.Analysis" => """
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using System.Threading;
            using System.Threading.Tasks;
            using KNE;
            using KNE.Analysis;

            var report = await AnalysisRules.AnalyzeAsync(new Inputs());
            if (!report.Findings.Any(f => f is { Code: "KNE203", File: "code.krl", Line: 4 }) ||
                !report.Findings.Any(f => f is { Code: "KNE309", File: "main.knegraph", BlockId: "ask" }) ||
                !report.Findings.Any(f => f is { Code: "KNE325", Line: 3 }) ||
                report.Statistics.ScenarioBlocks != 3 || report.Statistics.Dialogues != 1 ||
                AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name is "KNE" or "Game" or
                    "PresentationFramework" or "NLua" or "Veldrid" or "KNE.Scripting.Compiler" or "KNE.Shaders.Compiler"))
                throw new InvalidOperationException(string.Join(", ", report.Findings) + report.Statistics);
            Console.WriteLine(typeof(AnalysisRules).Assembly.GetName().Name);

            sealed class Inputs : AnalysisInput
            {
                public override string Name => "Memory";
                public override IEnumerable<string> Documents => ["main.knegraph", "code.krl"];
                public override Task<AnalysisProject> ReadConfigurationAsync(CancellationToken token) =>
                    Task.FromResult(new AnalysisProject(Name, "en", ["main.knegraph"], []));
                public override GraphicsFacts Graphics() => new("veldrid", "Veldrid", "auto", 0);
                public override Task<string> ReadAsync(string path, CancellationToken token) => Task.FromResult(
                    path == "code.krl" ? "function other()\n d('x','hello')\n background('big.png')\n call_scene('missing')\nend" :
                    "{\"Version\":1,\"FunctionName\":\"main\",\"Nodes\":[{\"Id\":\"start\",\"Kind\":\"Start\",\"Next\":\"ask\"}," +
                    "{\"Id\":\"ask\",\"Kind\":\"Choice\",\"Options\":[{\"Text\":\"\",\"Target\":\"end\"},{\"Text\":\"yes\",\"Target\":\"end\"}]}," +
                    "{\"Id\":\"end\",\"Kind\":\"End\"}]}");
                public override AssetFacts Asset(AssetKind kind, string resource) => new(true, 8192, 128);
                public override string Compile(string path, GraphDocumentData graph, CancellationToken token) => "function main() end";
                public override string CompileCalculation(GraphNodeData node) => throw new NotSupportedException();
                public override (string Target, string Screen) CheckShader(string path, GraphDocumentData graph) => throw new NotSupportedException();
                public override Task<SyntaxResult> CheckSyntaxAsync(string path, string prepared, CancellationToken token) =>
                    Task.FromResult(new SyntaxResult());
            }
            """,
            "KNE.Shaders.Compiler" => """
            using System;
            using System.IO;
            using System.Linq;
            using KNE;
            var graph = GraphDocument.Parse(File.ReadAllText("nested.kneshader"));
            var result = ShaderCompiler.Compile(graph, "nested.kneshader", node =>
                node.Path == "game/negative.kneshader"
                    ? new ShaderInclude(node.Path, () => GraphDocument.Parse(File.ReadAllText("negative.kneshader")))
                    : throw new InvalidOperationException());
            if (result.Glsl != File.ReadAllText("nested.glsl") || result.IsIdentity || result.Animated ||
                AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name is
                    "KNE" or "Game" or "PresentationFramework" or "Veldrid" or "Veldrid.SPIRV" or "KNE.Scripting.Compiler"))
                throw new InvalidOperationException();
            Console.WriteLine(typeof(ShaderCompiler).Assembly.GetName().Name);
            """,
            "KNE.Scripting.Compiler" => """
            using System;
            using System.Linq;
            using KNE;
            var scene = GraphDocument.Parse("{\"Nodes\":[{\"Id\":\"a\",\"Kind\":\"Start\",\"Next\":\"b\"},{\"Id\":\"b\",\"Kind\":\"End\",\"EndAction\":\"Menu\"}]}");
            var compiler = new ScriptCompiler();
            var run = compiler.Compile(scene);
            const string lua = "-- note\r\nreturn 42\r\n";
            var draft = VisualLuaCompiler.ParseSource(lua);
            var lines = new System.Collections.Generic.Dictionary<string, int>();
            if (VisualLuaCompiler.Compile(GraphDocument.Parse(draft.Serialize()), lines) != lua ||
                lines[draft.Nodes.Single(n => n.Lua != null).Id] != 2)
                throw new InvalidOperationException();
            if (!run.Source.Contains("kne_end(") || compiler.Compile(scene, subsystem: true).Source.Contains("kne_end(") ||
                !compiler.Compile(scene, editorPreview: true).Source.Contains("kne_editor_node(") ||
                !run.Source.Split('\n')[run.NodeLines["b"] - 1].Contains("kne_runtime_node(\"b\")") ||
                AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name is "KNE" or "Game" or "PresentationFramework" or "NLua"))
                throw new InvalidOperationException();
            Console.WriteLine(typeof(ScriptCompiler).Assembly.GetName().Name);
            """,
            "KNE.Scripting.Graph" => """
            using System;
            using System.Linq;
            using KNE;
            var library = typeof(ScriptNodeKind).Assembly;
            var scene = GraphDocument.Parse("{\"Nodes\":[{\"Id\":\"n\",\"Kind\":\"Condition\"}]}");
            if (GraphDocument.Parse(scene.Serialize()).Nodes.Single().Kind != ScriptNodeKind.Branching ||
                !ScriptPaths.IsVisualPath("draft.KNEGRAPH") ||
                !GraphDocument.Parse("{\"IsShader\":true}").IsShader ||
                !GraphDocument.Parse("{\"IsVisualLua\":true}").IsVisualLua)
                throw new InvalidOperationException();
            new TextInputSettings().Validate();
            new OptionLockSettings().Validate();
            var choice = new CommandDefaults(ScriptNodeKind.TimedChoice);
            if (choice.ChoicePlacement != ChoicePlacement.AboveCenter ||
                CommandPorts.Outputs(ScriptNodeKind.TimedChoice, choice.Options.Count).Count != 2 ||
                LuaCommands.Blocks["if"].CreateSettings().Otherwise != "\nelse\n" ||
                ShaderCommands.Outputs(ScriptNodeKind.ShaderSplit).Length != 4 ||
                !CommandCatalog.IsCategory("narrative") ||
                SystemCommands.DefaultOperand("video_width").Value != "640")
                throw new InvalidOperationException();
            if (new[] { typeof(ScriptEndAction), typeof(ScriptValueKind), typeof(ScriptComparison) }
                    .Any(t => t.Assembly != library) ||
                AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name is "KNE" or "Game" or "PresentationFramework"))
                throw new InvalidOperationException();
            Console.WriteLine(library.GetName().Name);
            """,
            "KNE.Scripting.Syntax" => """
            using KNE;
            if (LuaSyntax.Parse("read_text_file")[0].Kind != LuaTokenKind.Function ||
                !LuaSource.InspectOpening("freeze_and_scan()").UsesFiles ||
                LuaIndentation.Columns("\t") != 4 || !InlineText.Parse("{b}Hello{/b}").Runs[0].Bold)
                throw new InvalidOperationException();
            Console.WriteLine(typeof(InlineText).Assembly.GetName().Name);
            """,
            _ => throw new ArgumentOutOfRangeException(nameof(module))
        });
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await GameBuildExporter.RunToolAsync("dotnet", ["build", "-c", "Release", "-nr:false", "-p:NuGetAudit=false"],
            consumer, null, timeout.Token);

        // CI uses its regular host. An isolated dotnet with only NETCore.App
        // installed additionally verifies that no Desktop Runtime is required.
        string? isolated = Environment.GetEnvironmentVariable("KNE_CORE_DOTNET");
        var lines = new List<string>();
        if (isolated != null)
        {
            await GameBuildExporter.RunToolAsync(isolated, ["--list-runtimes"], consumer, lines.Add, timeout.Token);
            Assert.NotEmpty(lines);
            Assert.All(lines, line => Assert.StartsWith("Microsoft.NETCore.App ", line));
            lines.Clear();
        }
        await GameBuildExporter.RunToolAsync(isolated ?? "dotnet", ["bin/Release/net11.0/Consumer.dll"],
            consumer, lines.Add, timeout.Token);
        Assert.Contains(module, lines);
        if (module == "KNE.Runtime.Presentation")
            await Phase4.PresentationTransport.RunAsync(isolated ?? "dotnet", consumer, timeout.Token);
    }
}
