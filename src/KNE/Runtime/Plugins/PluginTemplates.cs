// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Globalization;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.CodeAnalysis.CSharp;

namespace KNE;

internal static class PluginTemplates
{
    private static readonly JsonSerializerOptions ManifestOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    internal static void Create(string path, string author)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (!ApplicationPluginFiles.Supported(path)) throw new ArgumentException("Выберите .cs или .lua.");
        PathSafety.ValidateFileName(Path.GetFileName(path));
        PathSafety.RejectLinks(path);
        string name = Path.GetFileNameWithoutExtension(path);
        string version = PluginDeclarations.CurrentKneVersion;
        var date = DateOnly.FromDateTime(DateTime.Today);
        bool csharp = extension == ".cs";
        string? manifest = csharp ? null : Path.ChangeExtension(path, ".kneplugin.json");
        string manifestSource = Path.GetFileName(path);
        var folder = new DirectoryInfo(Path.GetDirectoryName(path)!);
        if (folder.Name.Equals("plugins", StringComparison.OrdinalIgnoreCase) && folder.Parent is { } project &&
            File.Exists(Path.Combine(project.FullName, "project.json")))
            manifestSource = Path.GetRelativePath(project.FullName, path).Replace('\\', '/');
        string readme = "Заполните описание плагина и укажите его лицензию.";
        string source = csharp
            ? $$"""
                using KNE;

                [KnePluginMetadata(Name = {{SymbolDisplay.FormatLiteral(name, quote: true)}}, Author = {{SymbolDisplay.FormatLiteral(author, quote: true)}},
                    CreatedAt = "{{date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}}", Version = "1.0.0",
                    CreatedWithKne = "{{version}}", MinimumKneVersion = "{{version}}",
                    Readme = {{SymbolDisplay.FormatLiteral(readme, quote: true)}}, Permissions = PluginPermission.None)]
                [KnePluginContribution("blocks", 0)]
                public sealed class NewPlugin : IKnePlugin
                {
                    public void Execute(IPluginContext context)
                    {
                        context.Log("Плагин загружен.");
                    }
                }
                """
            : "-- Ваш код Lua. Версия, права и дополнения описываются в файле .kneplugin.json.\n";
        bool sourceCreated = false, manifestCreated = false;
        try
        {
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            {
                sourceCreated = true;
                using var writer = new StreamWriter(stream);
                writer.WriteLine(source);
            }
            if (manifest != null)
            {
                using var stream = new FileStream(manifest, FileMode.CreateNew, FileAccess.Write);
                manifestCreated = true;
                JsonSerializer.Serialize(stream, new PluginManifest("plugin-" + Guid.NewGuid().ToString("N"), manifestSource)
                {
                    Name = name, Author = author, CreatedAt = date, Version = "1.0.0", CreatedWithKne = version,
                    MinimumKneVersion = version, Readme = readme, Permissions = PluginPermission.None, Contributions = []
                }, ManifestOptions);
            }
        }
        catch
        {
            if (manifestCreated) File.Delete(manifest!);
            if (sourceCreated) File.Delete(path);
            throw;
        }
    }
}
