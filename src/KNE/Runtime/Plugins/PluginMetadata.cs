// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using System.Text;
using System.Text.Json;

namespace KNE;

/// <summary>Reads publisher metadata without executing plugin code.</summary>
internal sealed record PluginMetadata(string Name, string Author, string CreatedAt, string Language, string Readme, string License,
    PluginDeclarations Declarations)
{
    internal static PluginMetadata Read(string source)
    {
        PluginManifest? manifest = ReadSidecar(source);
        string directory = Path.GetDirectoryName(source)!;
        var csharp = ReadCSharp(source);
        string? Field(string name) => csharp?.Fields.GetValueOrDefault(name);
        return new(Field("Name") ?? manifest?.Name ?? Path.GetFileName(source), Field("Author") ?? manifest?.Author ?? "Не указан",
            Field("CreatedAt") ?? manifest?.CreatedAt?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? "Не указана",
            Path.GetExtension(source).Equals(".lua", StringComparison.OrdinalIgnoreCase) ? "Lua" : "C#",
            Field("Readme") ?? ReadText(directory, manifest?.ReadmeFile) ?? manifest?.Readme ?? "Инструкция не предоставлена.",
            Field("License") ?? ReadText(directory, manifest?.LicenseFile) ?? manifest?.License ?? "Лицензия не указана.",
            csharp?.Declarations ?? PluginDeclarations.FromManifest(manifest));
    }

    internal static PluginDeclarations ReadDeclarations(string source, PluginManifest? manifest = null) =>
        ReadCSharp(source)?.Declarations ?? PluginDeclarations.FromManifest(manifest ?? ReadSidecar(source));

    private static PluginManifest? ReadSidecar(string source)
    {
        string path = Path.ChangeExtension(source, ".kneplugin.json");
        return File.Exists(path) ? ReadManifest(path) : null;
    }

    private static CSharpPluginMetadata? ReadCSharp(string source) =>
        Path.GetExtension(source).Equals(".cs", StringComparison.OrdinalIgnoreCase) && File.Exists(source) ? CSharpPluginMetadata.Read(source) : null;

    internal static PluginManifest ReadManifest(string path)
    {
        if (new FileInfo(path).Length > 65536) throw new InvalidDataException("Манифест плагина больше 64 КБ: " + path);
        var manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("Пустой манифест плагина: " + path);
        if (manifest.ApiVersion != 1) throw new InvalidDataException("Неподдерживаемая версия API плагина: " + path);
        return manifest;
    }

    private static string? ReadText(string directory, string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) return null;
        string path = PathSafety.ResolveRelative(directory, relative);
        if (new FileInfo(path).Length > 256 * 1024) throw new InvalidDataException("Документ плагина больше 256 КБ: " + relative);
        return File.ReadAllText(path, new UTF8Encoding(false, true));
    }
}
