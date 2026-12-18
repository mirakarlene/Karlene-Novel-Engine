// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using Xunit;

namespace KNE.Tests;

public sealed partial class ProjectBuildTests
{
    private static string ExtractCore(TempProject fixture)
    {
        using var zip = new ZipArchive(OpenEditorSources());
        string root = Path.Combine(fixture.Root, "Библиотека");
        GameBuildExporter.ExtractPlayerSource(zip, root, default);
        return Path.Combine(root, "src", "KNE.Core");
    }

    [Theory]
    [InlineData("ProjectReference", "../KNE/KNE.csproj")]
    [InlineData("PackageReference", "NLua")]
    [InlineData("FrameworkReference", "Microsoft.WindowsDesktop.App.WPF")]
    [InlineData("ReferencePathWithRefAssemblies", "Transitive.dll")]
    public async Task Core_RejectsForbiddenDependencies(string item, string value)
    {
        using var fixture = new TempProject();
        string core = ExtractCore(fixture);
        string file = Path.Combine(core, "KNE.Core.csproj");
        var project = XDocument.Load(file);
        project.Root!.Add(new XElement("ItemGroup", new XElement(item, new XAttribute("Include", value))));
        project.Save(file);

        // Query the actual guard without restoring a forbidden package or
        // asking MSBuild to resolve an intentionally cyclic project reference.
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var error = await Assert.ThrowsAsync<IOException>(() => GameBuildExporter.RunToolAsync("dotnet",
            ["msbuild", "KNE.Core.csproj", "-t:CheckKneCoreDependencies", "-nr:false", "-v:q"], core, null, timeout.Token));
        Assert.Contains("KNE1202", error.Message);
        Assert.Contains(Path.GetFileName(value), error.Message);
    }

    [Fact]
    public async Task Core_ConsoleConsumerRunsWithoutDesktopFramework()
    {
        using var fixture = new TempProject();
        string core = ExtractCore(fixture);
        string consumer = Directory.CreateDirectory(Path.Combine(core, "..", "Consumer")).FullName;
        File.WriteAllText(Path.Combine(consumer, "Consumer.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <OutputType>Exe</OutputType>
              </PropertyGroup>
              <ItemGroup><ProjectReference Include="../KNE.Core/KNE.Core.csproj" /></ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(consumer, "Program.cs"), """
            using KNE;
            var root = PathSafety.NormalizeDirectory(Environment.CurrentDirectory);
            PathSafety.ValidateFileName("scene.krl");
            if (PathSafety.ResolveRelative(root, "scene.krl") != Path.Combine(root, "scene.krl"))
                throw new InvalidOperationException();
            Console.WriteLine(typeof(PathSafety).Assembly.GetName().Name);
            """);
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
        Assert.Contains("KNE.Core", lines);
    }
}
