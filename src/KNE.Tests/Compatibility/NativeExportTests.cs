// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Xunit;

namespace KNE.Tests.Compatibility;

public sealed class NativeExportTests
{
    [Fact]
    public void NativeSourcesAreIndependent()
    {
        using var source = typeof(GameBuildExporter).Assembly.GetManifestResourceStream("KNE.NativeSource.zip");
        Assert.NotNull(source);
        using var archive = new ZipArchive(source);
        var names = archive.Entries.Select(e => e.FullName.Replace('\\', '/')).ToArray();
        Assert.Contains("src/KNE.Player.Native/KNE.Player.Native.csproj", names);
        Assert.Contains("src/KNE/Player/UnsupportedProjectException.cs", names);
        Assert.Contains("src/Lidara.UI/LICENSE", names);
        Assert.DoesNotContain(names, n => n.Contains("Kne.PlayerProbe") || n.EndsWith("Recovery.cs.txt"));
        Assert.DoesNotContain(names, n => n.EndsWith(".xaml") || n.EndsWith("/KNE.csproj") ||
            n.Contains("/Editor/") || n.Contains("/KNE.Editor.") || n.Contains("PlayerContent/"));
    }

    [Fact]
    public async Task ExportChoiceIsIndependentFromTheMachineProfile()
    {
        using var copy = new CompatibilityProject("C");
        var build = ProjectBuildSettingsStore.Load(copy.Root);
        Assert.Equal("wpf", build.BuildShell);
        await ProjectBuildSettingsStore.SaveAsync(copy.Root, build with { BuildShell = "lidara" });
        Assert.Equal("lidara", ProjectBuildSettingsStore.Load(copy.Root).BuildShell);
        Assert.Throws<InvalidDataException>(() => (build with { BuildShell = "auto" }).Validate());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefuseUnsupportedScriptsBeforePublishing(bool test)
    {
        using var copy = new CompatibilityProject("C");
        var output = Directory.CreateTempSubdirectory("kne-export-deny-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(copy.Root, "game/scenes/main.krl"),
                "function main()\n    local value = 42\nend");
            var profile = new ProjectBuildSettings { GameId = Guid.NewGuid().ToString("N"), BuildShell = "lidara" };
            await ProjectBuildSettingsStore.SaveAsync(copy.Root, profile);
            var project = await copy.LoadAsync();
            var config = Path.Combine(copy.Root, "engine/build.json");
            var before = File.ReadAllBytes(config);
            var names = GameBuildExporter.OutputNames(project.CreationName, profile, test);
            var previous = Directory.CreateDirectory(Path.Combine(output.FullName, names.Directory)).FullName;
            await File.WriteAllTextAsync(Path.Combine(previous, ".kne-build.json"), System.Text.Json.JsonSerializer.Serialize(new { profile.GameId }));
            var exe = Path.Combine(previous, names.Executable);
            await File.WriteAllTextAsync(exe, "previous build");
            var denial = await Assert.ThrowsAsync<IOException>(() =>
                new GameBuildExporter().BuildAsync(project, profile, output.FullName, test));
            Assert.Contains("game/scenes/main.krl:2", denial.Message);
            Assert.Contains("Оболочка сборки", denial.Message);
            Assert.Contains("WPF", denial.Message);
            Assert.DoesNotContain("MakeAppx", denial.Message);
            Assert.Equal(before, File.ReadAllBytes(config));
            Assert.Equal("previous build", await File.ReadAllTextAsync(exe));
            Assert.Single(output.GetFileSystemInfos());
        }
        finally { output.Delete(true); }
    }

    [Fact]
    public async Task RejectedFirstReleaseDoesNotPersistAutomaticDefaults()
    {
        using var copy = new CompatibilityProject("C");
        var output = Directory.CreateTempSubdirectory("kne-export-defaults-");
        try
        {
            var config = Path.Combine(copy.Root, "engine/build.json");
            var metadata = Path.Combine(copy.Root, "project.json");
            await File.WriteAllTextAsync(config, """{"build_shell":"lidara"}""");
            await File.WriteAllTextAsync(Path.Combine(copy.Root, "game/scenes/main.krl"),
                "function main()\n    local value = 42\nend");
            var before = File.ReadAllBytes(config);
            var projectBefore = File.ReadAllBytes(metadata);
            var project = await copy.LoadAsync();
            var options = ProjectBuildSettingsStore.Load(copy.Root);
            var denial = await Assert.ThrowsAsync<IOException>(() => new GameBuildExporter().BuildReleaseAsync(
                project, options, Path.Combine(output.FullName, "projects"), null, CancellationToken.None));
            Assert.Contains("Оболочка сборки", denial.Message);
            Assert.Equal(before, File.ReadAllBytes(config));
            Assert.Equal(projectBefore, File.ReadAllBytes(metadata));
            Assert.Empty(options.GameId);
            Assert.Empty(options.ReleasePath);
        }
        finally { output.Delete(true); }
    }

    [ExportSmokeTheory]
    [InlineData("framework_dependent")]
    [InlineData("portable")]
    [InlineData("single_file")]
    [InlineData("self_contained")]
    [InlineData("msix")]
    public async Task NativeBuild(string mode)
    {
        using var copy = new CompatibilityProject("C");
        // Directory.Move publishes the evidence atomically only on the same
        // volume. A checkout can live on a different drive from %TEMP%.
        string? evidence = Environment.GetEnvironmentVariable("KNE_NATIVE_EVIDENCE");
        var output = string.IsNullOrEmpty(evidence)
            ? Directory.CreateTempSubdirectory("kne-export-native-")
            : Directory.CreateDirectory(Path.Combine(evidence, $"kne-export-native-{Guid.NewGuid():N}"));
        try
        {
            var profile = new ProjectBuildSettings
            {
                BuildShell = "lidara", GameId = Guid.NewGuid().ToString("N"), ReleaseMode = mode,
                SaveLocation = mode == "single_file" ? "local" : "appdata"
            };
            if (mode is "single_file" or "self_contained")
                await File.WriteAllTextAsync(Path.Combine(copy.Root, "engine", "security.json"),
                    System.Text.Json.JsonSerializer.Serialize(new ProjectSecuritySettings { EncryptScripts = true }, EngineSettings.JsonOptions));
            string options = Path.Combine(copy.Root, "engine", "game.json");
            var game = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(options))!;
            game["auto_save"] = true;
            await File.WriteAllTextAsync(options, game.ToJsonString());
            var exporter = new GameBuildExporter();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
            var project = await copy.LoadAsync();
            GameBuildResult build;
            if (mode == "framework_dependent")
            {
                await ProjectBuildSettingsStore.SaveAsync(copy.Root, profile);
                build = await exporter.BuildReleaseAsync(project, ProjectBuildSettingsStore.Load(copy.Root),
                    Path.Combine(output.FullName, "projects"), null, timeout.Token);
                Assert.Equal(ProjectBuildSettings.DefaultOutput(copy.Root, Path.Combine(output.FullName, "projects")),
                    ProjectBuildSettingsStore.Load(copy.Root).ReleasePath);
            }
            else build = await exporter.BuildAsync(project, profile, output.FullName, token: timeout.Token);
            Assert.True(File.Exists(build.Executable));
            var folder = Path.GetDirectoryName(build.Executable)!;
            foreach (var license in new[] { "LICENSE", "LICENSE-EXCEPTION", "LICENSE-Lidara.UI", "KNE-Runtime-Source.zip" })
                Assert.True(File.Exists(Path.Combine(build.Directory, "runtime-source", license)));
            if (mode == "single_file") Assert.Single(Directory.GetFiles(folder).Select(Path.GetFileName));
            else Assert.True(File.Exists(build.Package));
            Assert.DoesNotContain(Directory.GetFiles(folder, "*", SearchOption.AllDirectories),
                path => Path.GetFileName(path) is "KNE.dll" or "PresentationFramework.dll" or "PresentationCore.dll" or "ICSharpCode.AvalonEdit.dll");
            foreach (var library in Directory.EnumerateFiles(folder, "*.dll").Where(path =>
                Path.GetFileName(path).StartsWith("KNE.") || Path.GetFileName(path).StartsWith("Lidara.") || Path.GetFileName(path) == "Game.dll"))
            {
                using var pe = new PEReader(File.OpenRead(library));
                var metadata = pe.GetMetadataReader();
                Assert.DoesNotContain(metadata.AssemblyReferences.Select(reference =>
                    metadata.GetString(metadata.GetAssemblyReference(reference).Name)),
                    name => name is "PresentationFramework" or "PresentationCore" or "WindowsBase" or "System.Windows.Forms" or
                        "KNE" or "ICSharpCode.AvalonEdit" || name.StartsWith("KNE.Editor."));
            }
            if (mode == "portable")
            {
                string saves = Directory.CreateDirectory(Path.Combine(folder, "saves")).FullName;
                string slot = Path.Combine(saves, "control.txt");
                await File.WriteAllTextAsync(slot, "local");
                await exporter.BuildAsync(project, profile, output.FullName, token: timeout.Token);
                Assert.Equal("local", await File.ReadAllTextAsync(slot));
                using var package = ZipFile.OpenRead(build.Package!);
                Assert.DoesNotContain(package.Entries, item => item.Name == "control.txt");
            }
            if (!string.IsNullOrEmpty(evidence))
            {
                // Capture only a fresh synthetic game's output. Never overwrite an earlier run.
                await File.WriteAllTextAsync(Path.Combine(build.Directory, "expected-saves.txt"),
                    profile.EffectiveSaveLocation == "local" ? "local" : profile.GameId);
                Directory.Move(build.Directory, Path.Combine(evidence, mode));
            }
        }
        finally { output.Delete(true); }
    }
}
