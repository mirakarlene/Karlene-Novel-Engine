// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Xml.Linq;

namespace Kne.DependencyMap;

internal sealed record Build(string Role, string Directory, JsonElement Data)
{
    internal static readonly Dictionary<string, string> Foundations = new(StringComparer.Ordinal)
    {
        // Cycles.Order lists consumers before their dependencies.
        // Editor-only. Player inputs are independently read from the archive.
        ["KNE.Editor.Workspace"] = "Editor.Workspace",
        ["KNE.Editor.UI"] = "Editor.UI",
        ["KNE.Editor.Core"] = "Editor.Core",
        ["KNE.Persistence"] = "Persistence",
        ["KNE.Assets"] = "Assets",
        ["KNE.Core"] = "Core",
        ["KNE.Scripting.Lua"] = "Scripting.Lua",
        ["KNE.Runtime.Core"] = "Runtime.Core",
        ["KNE.Runtime.Ipc"] = "Runtime.Ipc",
        ["KNE.Plugins.Contracts"] = "Plugins.Contracts",
        ["KNE.Runtime.Presentation"] = "Runtime.Presentation",
        ["KNE.Runtime.Contracts"] = "Runtime.Contracts",
        ["KNE.Diagnostics"] = "Diagnostics",
        // "Projects" already denotes the host folder with ProjectInfo and the loader.
        ["KNE.Projects"] = "KNE.Projects",
        ["KNE.Analysis"] = "KNE.Analysis",
        ["KNE.Shaders.Compiler"] = "Shaders.Compiler",
        ["KNE.Scripting.Compiler"] = "Scripting.Compiler",
        ["KNE.Scripting.Graph"] = "Scripting.Graph",
        ["KNE.Scripting.Syntax"] = "Scripting.Syntax"
    };

    internal string Property(string key) => Data.GetProperty("Properties").GetProperty(key).GetString()!;
    internal IEnumerable<JsonElement> Items(string key) => Data.GetProperty("Items").GetProperty(key).EnumerateArray();
    internal IEnumerable<string> Paths(string key) => Items(key).Select(i => i.GetProperty("FullPath").GetString()!);
    internal string Relative(string path) => Path.GetRelativePath(Directory, path).Replace('\\', '/');

    private static void Run(string cwd, string executable, params string[] arguments)
    {
        var info = new ProcessStartInfo(executable) { WorkingDirectory = cwd, UseShellExecute = false };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var child = Process.Start(info)!;
        child.WaitForExit();
        if (child.ExitCode != 0) throw new InvalidOperationException($"{executable} exited with {child.ExitCode}");
    }

    private static Build Compile(string stage, string project, string role, params string[] properties)
    {
        Console.WriteLine($"Building {role}");
        string json = Path.Combine(stage, role + ".json");
        var directory = Path.GetDirectoryName(project)!;
        Run(directory, "dotnet", ["msbuild", Path.GetFileName(project), "-nologo", "-v:q", "-restore", "-t:Build",
            "-p:Configuration=Release", "-p:EmitCompilerGeneratedFiles=true", "-getResultOutputFile:" + json,
            "-getItem:Compile,ReferencePathWithRefAssemblies,ProjectReference,PackageReference,FrameworkReference,Resource,Page,ApplicationDefinition,EmbeddedResource",
            "-getProperty:DefineConstants,AssemblyName,ProjectAssetsFile,TargetPath,TargetFramework,LangVersion,RootNamespace,CompilerGeneratedFilesOutputPath,StartupObject,RuntimeIdentifier,UseWPF,NETCoreSdkVersion",
            .. properties]);
        return new(role, directory, JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(json)));
    }

    internal static void Capture(string repo, string stage, Report report)
    {
        // Only committed inputs enter this snapshot. In particular, never glob private projects or local build output.
        string archive = Path.Combine(stage, "repo.zip"), checkout = Path.Combine(stage, "checkout");
        Run(repo, "git", "archive", "--format=zip", "-o", archive, "HEAD", "src", "LICENSE", "LICENSE-EXCEPTION");
        ZipFile.ExtractToDirectory(archive, checkout);
        string src = Path.Combine(checkout, "src");
        foreach (var (name, role) in Foundations)
        {
            var module = Compile(stage, Path.Combine(src, name, name + ".csproj"), role);
            report.Analyze(module);
            // Resolve the exporter's dependencies from this snapshot. Loading
            // from streams leaves no Windows locks on the temporary checkout.
            using var stream = File.OpenRead(module.Property("TargetPath"));
            AssemblyLoadContext.Default.LoadFromStream(stream);
        }
        var editor = Compile(stage, Path.Combine(src, "KNE", "KNE.csproj"), "Editor");
        report.Analyze(editor);
        var tests = Compile(stage, Path.Combine(src, "KNE.Tests", "KNE.Tests.csproj"), "Tests");
        report.Analyze(tests);

        // Use the actual embedded sources and exporter, not a second hand-written set of player flags.
        // Prepare the minimal framework-dependent compile fixture. No user project or scripts are executed.
        var assembly = Assembly.Load(File.ReadAllBytes(editor.Property("TargetPath")));
        string player;
        using (var stream = assembly.GetManifestResourceStream("KNE.BuildSource.zip")!)
        using (var zip = new ZipArchive(stream))
        {
            foreach (var entry in zip.Entries.Where(e => e.Name.Length != 0)) report.Archive.Add(entry.FullName);
            var extract = assembly.GetType("KNE.GameBuildExporter", true)!
                .GetMethod("ExtractPlayerSource", BindingFlags.NonPublic | BindingFlags.Static)!;
            player = (string)extract.Invoke(null, [zip, Path.Combine(stage, "player"), CancellationToken.None])!;
        }
        var settings = Activator.CreateInstance(assembly.GetType("KNE.ProjectBuildSettings", true)!)!;
        settings.GetType().GetProperty("ReleaseMode")!.SetValue(settings, "framework_dependent");
        var factory = assembly.GetType("KNE.GameBuildExporter", true)!
            .GetMethod("CreatePlayerProperties", BindingFlags.NonPublic | BindingFlags.Static)!;
        var props = (XDocument)factory.Invoke(null, ["DependencyMap", settings])!;
        props.Save(Path.Combine(player, "KnePlayer.props"));
        File.WriteAllText(Path.Combine(player, "kne-player.json"), "{}");
        var game = Compile(stage, Path.Combine(player, "KNE.csproj"), "Player",
            "-p:KnePlayerBuild=true", "-p:RuntimeIdentifier=win-x64", "-p:SelfContained=false");
        if (!game.Property("DefineConstants").Split(';').Contains("KNE_PLAYER") ||
            game.Property("AssemblyName") != "Game" || editor.Property("DefineConstants").Split(';').Contains("KNE_PLAYER"))
            throw new InvalidDataException("Unexpected player/editor compilation flags.");
        report.Analyze(game);
    }
}
