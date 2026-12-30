// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;

namespace Kne.DependencyMap;

internal static class PackageMap
{
    // The historical build map describes KNE.csproj (WPF). Inspect the delivered
    // binaries separately, without loading either assembly named KNE into the tool.
    internal static void Write(string directory, string output)
    {
        var lines = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var role in new[] { "KNE", "NativePlayer/KNE.Player.Native" })
        {
            string entry = Path.Combine(directory, role);
            string root = Path.GetDirectoryName(entry)!;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(entry + ".deps.json"));
            var data = doc.RootElement;
            var target = data.GetProperty("targets").GetProperty(data.GetProperty("runtimeTarget").GetProperty("name").GetString()!);
            var projects = data.GetProperty("libraries").EnumerateObject()
                .Where(x => x.Value.GetProperty("type").GetString() == "project")
                .Select(x => x.Name).ToArray();
            if (!projects.Any(x => x.StartsWith(Path.GetFileName(role) + "/", StringComparison.Ordinal)))
                throw new InvalidDataException($"Missing application in {role}");
            foreach (string project in projects)
            {
                var definition = target.GetProperty(project);
                if (definition.TryGetProperty("dependencies", out var dependencies))
                    foreach (var reference in dependencies.EnumerateObject())
                        lines.Add($"{role}\t{project}\tdependency\t{reference.Name}/{reference.Value.GetString()}");
                foreach (var file in definition.GetProperty("runtime").EnumerateObject())
                {
                    if (Path.GetFileName(file.Name) != file.Name || !file.Name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"Unexpected project output {file.Name}");
                    using var stream = File.OpenRead(Path.Combine(root, file.Name));
                    using var image = new PEReader(stream);
                    var metadata = image.GetMetadataReader();
                    foreach (var handle in metadata.AssemblyReferences)
                    {
                        var reference = metadata.GetAssemblyReference(handle);
                        string name = metadata.GetString(reference.Name);
                        if (name is "PresentationFramework" or "PresentationCore" or "System.Xaml" or
                            "ICSharpCode.AvalonEdit" or "WindowsBase" or "KNE.Plugins.Contracts")
                            throw new InvalidDataException($"Unexpected reference {project} -> {name}");
                        lines.Add($"{role}\t{project}\tassembly\t{name}/{reference.Version}");
                    }
                }
            }
            Console.WriteLine($"{role} · {projects.Length} projects");
        }
        using var writer = new StreamWriter(new FileStream(output, FileMode.CreateNew, FileAccess.Write));
        writer.WriteLine("Role\tProject\tKind\tReference");
        foreach (var line in lines) writer.WriteLine(line);
    }
}
