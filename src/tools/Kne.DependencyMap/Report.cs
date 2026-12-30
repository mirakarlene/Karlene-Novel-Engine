// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;

namespace Kne.DependencyMap;

internal sealed partial class Report
{
    internal List<string> Archive { get; } = [];

    // Coalesce identical rows between editor and player. Keep evidence separate when a conditional changes it.
    private readonly Dictionary<string, Dictionary<string, SortedSet<string>>> tables = [];
    private readonly Dictionary<string, string> headers = [];

    private void Add(string name, string header, string role, params string[] values)
    {
        if (!tables.TryGetValue(name, out var rows))
        {
            tables[name] = rows = new(StringComparer.Ordinal);
            headers[name] = "Build\t" + header.Replace(' ', '\t');
        }
        var key = string.Join('\t', values.Select(v => string.IsNullOrWhiteSpace(v)
            ? "-" : v.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim()));
        if (!rows.TryGetValue(key, out var roles)) rows[key] = roles = new(StringComparer.Ordinal);
        roles.Add(role);
    }

    private void Inventory(Build build)
    {
        string role = build.Role;
        foreach (var key in new[] { "AssemblyName", "TargetFramework", "UseWPF", "RuntimeIdentifier", "RootNamespace",
                     "StartupObject", "LangVersion", "DefineConstants" })
            Add("build", "Kind Value", role, key, build.Property(key));

        foreach (var key in new[] { "ProjectReference", "FrameworkReference" })
        {
            var items = build.Items(key).Select(i => i.GetProperty("Identity").GetString()!.Replace('\\', '/'));
            foreach (string value in items.DefaultIfEmpty("-")) Add("build", "Kind Value", role, key, value);
        }

        // Assets supplies resolved versions and dependency chains even under Central Package Management.
        var direct = build.Items("PackageReference").Select(i => i.GetProperty("Identity").GetString()!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        using var assets = JsonDocument.Parse(File.ReadAllText(build.Property("ProjectAssetsFile")));
        // Include transitive and build-only dependencies, even when they
        // produce no reference in the emitted assembly.
        if (Build.Foundations.ContainsValue(role))
        {
            foreach (var library in assets.RootElement.GetProperty("libraries").EnumerateObject())
            {
                if (role == "Scripting.Lua" && library.Value.GetProperty("type").GetString() == "package" &&
                    library.Name is "NLua/1.7.9" or "KeraLua/1.4.9")
                    continue;
                // Match paths in the restored graph as well as assembly names.
                if (library.Value.GetProperty("type").GetString() == "project" &&
                    (role, library.Value.GetProperty("msbuildProject").GetString()?.Replace('\\', '/')) is
                        ("Assets" or "Persistence", "../KNE.Core/KNE.Core.csproj") or
                        ("Editor.UI", "../Lidara.UI/src/Lidara.UI.Core/Lidara.UI.Core.csproj" or "../KNE.Editor.Core/KNE.Editor.Core.csproj") or
                        ("Persistence", "../KNE.Projects/KNE.Projects.csproj") or
                        ("Scripting.Lua", "../KNE.Runtime.Core/KNE.Runtime.Core.csproj") or
                        ("Scripting.Lua" or "Runtime.Core" or "Runtime.Ipc" or "Runtime.Presentation" or "Persistence", "../KNE.Runtime.Contracts/KNE.Runtime.Contracts.csproj") or
                        ("Editor.UI" or "Editor.Core" or "Scripting.Graph" or "Scripting.Compiler" or "Shaders.Compiler" or "KNE.Analysis" or "Runtime.Contracts" or "Runtime.Core" or "Runtime.Ipc" or "Runtime.Presentation" or "Persistence" or "Scripting.Lua", "../KNE.Scripting.Syntax/KNE.Scripting.Syntax.csproj") or
                        ("Editor.UI" or "Editor.Core" or "Scripting.Compiler" or "Shaders.Compiler" or "KNE.Analysis" or "Runtime.Contracts" or "Runtime.Core" or "Runtime.Ipc" or "Runtime.Presentation" or "Persistence" or "Scripting.Lua", "../KNE.Scripting.Graph/KNE.Scripting.Graph.csproj"))
                    continue;
                throw new InvalidDataException($"{role} has an unexpected dependency: {library.Name}");
            }
        }
        var target = assets.RootElement.GetProperty("targets").GetProperty(
            build.Property("TargetFramework") + (build.Property("RuntimeIdentifier") == "" ? "" : "/" + build.Property("RuntimeIdentifier")));
        foreach (var library in target.EnumerateObject())
        {
            if (library.Value.GetProperty("type").GetString() != "package") continue;
            var id = library.Name.Split('/')[0];
            var dependencies = library.Value.TryGetProperty("dependencies", out var deps)
                ? string.Join(',', deps.EnumerateObject().Select(d => d.Name).Order(StringComparer.Ordinal)) : "";
            Add("packages", "Package Source Dependencies", role, library.Name, direct.Remove(id) ? "direct" : "transitive", dependencies);
            // Non-RID builds contain candidates for multiple platforms. Limit this inventory to Windows x64.
            foreach (var group in new[] { "native", "runtimeTargets" })
            {
                if (!library.Value.TryGetProperty(group, out var files)) continue;
                foreach (var asset in files.EnumerateObject())
                    if (asset.Name.EndsWith(".dll") && (group == "native" ||
                        asset.Value.GetProperty("assetType").GetString() == "native" &&
                        asset.Value.GetProperty("rid").GetString() is "win" or "win-x64"))
                        Add("native", "Package Asset", role, library.Name, asset.Name);
            }
        }
        if (direct.Count > 0) throw new InvalidDataException("Unresolved references: " + string.Join(", ", direct));

        foreach (string kind in new[] { "Resource", "ApplicationDefinition", "Page", "EmbeddedResource" })
        foreach (var item in build.Items(kind))
        {
            var path = item.GetProperty("FullPath").GetString()!;
            var name = item.TryGetProperty("LogicalName", out var logical) ? logical.GetString() : "";
            if (path.EndsWith(".xaml"))
            {
                var xml = XDocument.Load(path);
                name = (string?)xml.Root!.Attribute(XName.Get("Class", "http://schemas.microsoft.com/winfx/2006/xaml"));
                foreach (var uri in xml.Descendants().Attributes("Source").Select(a => a.Value).Where(v => !v.StartsWith('{')))
                    Add("resources", "Kind Path Identity", role, "Source", build.Relative(path), uri);
            }
            Add("resources", "Kind Path Identity", role, kind, build.Relative(path), name ?? "");
        }

        // Check the emitted PE too. Generated WPF resources and assembly references need not match source item names.
        using var pe = new PEReader(File.OpenRead(build.Property("TargetPath")));
        var metadata = pe.GetMetadataReader();
        foreach (var handle in metadata.ExportedTypes)
        {
            var type = metadata.GetExportedType(handle);
            if (!type.IsForwarder) continue;
            var destination = metadata.GetAssemblyReference((AssemblyReferenceHandle)type.Implementation);
            Add("forwarders", "Assembly Type Destination", role, build.Property("AssemblyName"),
                metadata.GetString(type.Namespace) + "." + metadata.GetString(type.Name), metadata.GetString(destination.Name));
        }
        foreach (var resource in metadata.ManifestResources)
            Add("resources", "Kind Path Identity", role, "Manifest", build.Property("AssemblyName"),
                metadata.GetString(metadata.GetManifestResource(resource).Name));
        foreach (var reference in metadata.AssemblyReferences)
        {
            var assembly = metadata.GetAssemblyReference(reference);
            Add("assemblies", "Assembly Version", role, metadata.GetString(assembly.Name), assembly.Version.ToString());
        }
    }

    internal void Write(string directory)
    {
        foreach (var file in Archive) Add("archive", "Path", "Player", file);
        var index = new List<string> { "Table\tRows\tSHA256" };
        foreach (var (name, rows) in tables.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            var lines = rows.OrderBy(r => r.Key, StringComparer.Ordinal)
                .Select(r => string.Join('+', r.Value) + "\t" + r.Key).Prepend(headers[name]);
            string path = Path.Combine(directory, name + ".tsv");
            File.WriteAllText(path, string.Join('\n', lines) + "\n");
            index.Add($"{name}\t{rows.Count}\t{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))}");
            Console.WriteLine($"{name}: {rows.Count}");
        }
        File.WriteAllText(Path.Combine(directory, "index.tsv"), string.Join('\n', index) + "\n");
    }
}
