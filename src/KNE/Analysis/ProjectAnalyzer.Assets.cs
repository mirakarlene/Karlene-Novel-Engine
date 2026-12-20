// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text.Json;

namespace KNE;

public static partial class ProjectAnalyzer
{
    private sealed class AssetAnalysis(IAnalysisInput input, List<ProjectDiagnostic> findings)
    {
        internal void Check(AssetKind kind, string path, int? line, string resource, string? block = null)
        {
            try
            {
                var size = input.Asset(kind, resource);
                if (!size.Exists)
                    Add(kind == AssetKind.Script ? ProjectDiagnosticSeverity.Warning : ProjectDiagnosticSeverity.Error,
                        "KNE302", "Не найден ресурс с буквальным путём: " + resource);
                else if (kind == AssetKind.Audio)
                {
                    // Report missing files first and unsupported formats as warnings.
                    // Resolve would reject the format before checking existence.
                    string extension = Path.GetExtension(resource);
                    if (!ResourcePaths.IsAudioExtension(extension))
                        Add(ProjectDiagnosticSeverity.Warning, "KNE321", "Неподдерживаемый формат аудио: " + resource);
                    else if (extension.Equals(".wav", StringComparison.OrdinalIgnoreCase))
                        Add(ProjectDiagnosticSeverity.Information, "KNE704", "Используется WAV вместо MP3: " + resource);
                }
                else if (kind == AssetKind.Image)
                {
                    if (size.Width > 4096 || size.Height > 4096)
                        Add(ProjectDiagnosticSeverity.Warning, "KNE325", $"Изображение {size.Width}×{size.Height} превышает 4096 пикселей по одной из сторон: {resource}");
                }
            }
            catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
            { Add(ProjectDiagnosticSeverity.Error, "KNE204", "Недопустимый путь ресурса «" + resource + "»: " + error.Message); }

            void Add(ProjectDiagnosticSeverity severity, string code, string message) =>
                findings.Add(new(severity, code, path, line, message, block));
        }
    }

    private static void AnalyzeGameOptions(JsonElement options, string path, List<ProjectDiagnostic> findings)
    {
        if (options.TryGetProperty("rollback_depth", out var depth) && depth.ValueKind == JsonValueKind.Number &&
            depth.TryGetInt32(out int count) && count > 500)
            findings.Add(new(ProjectDiagnosticSeverity.Warning, "KNE324", path, null,
                "Глубина отката больше 500. Сохранения могут занимать больше места."));
        if (options.TryGetProperty("auto_save", out var autosave) && autosave.ValueKind == JsonValueKind.False)
            findings.Add(new(ProjectDiagnosticSeverity.Information, "KNE708", path, null, "Автосохранение отключено."));
    }

    private static bool CheckShaderTopology(VisualScript graph, string path, List<ProjectDiagnostic> findings, CancellationToken token)
    {
        var nodes = graph.Nodes.Where(ShaderLibrary.IsData).ToDictionary(node => node.Id, StringComparer.Ordinal);
        bool output = nodes.Values.Any(node => node.Kind == ScriptNodeKind.ShaderOutput);
        if (!output) findings.Add(new(ProjectDiagnosticSeverity.Error, "KNE502", path, null, "В шейдере нет Fragment Output."));

        var inputs = nodes.Values.ToDictionary(node => node.Id, _ => 0, StringComparer.Ordinal);
        var edges = nodes.Values.SelectMany(node => node.Shader?.Inputs.Values.Where(pin => nodes.ContainsKey(pin.Node))
            .Select(pin => (Source: pin.Node, Consumer: node.Id)) ?? []).ToLookup(edge => edge.Source, edge => edge.Consumer);
        foreach (var group in edges)
            foreach (string consumer in group) inputs[consumer]++;
        var ready = new Queue<string>(inputs.Where(entry => entry.Value == 0).Select(entry => entry.Key));
        while (ready.TryDequeue(out var resolved))
        {
            token.ThrowIfCancellationRequested();
            foreach (string consumer in edges[resolved])
                if (--inputs[consumer] == 0) ready.Enqueue(consumer);
        }
        // A leftover node may depend on the cycle. Walk backwards through leftover
        // inputs until a node repeats so the diagnostic points inside the cycle.
        string? blocked = inputs.FirstOrDefault(entry => entry.Value > 0).Key;
        if (blocked == null) return output;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (visited.Add(blocked))
            blocked = nodes[blocked].Shader!.Inputs.Values.First(pin => inputs.GetValueOrDefault(pin.Node) > 0).Node;
        findings.Add(new(ProjectDiagnosticSeverity.Error, "KNE503", path, null, "Цикл значений в шейдерном графе.", blocked));
        return false;
    }
}
