// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text.Json;

namespace KNE.Analysis;

public static partial class AnalysisRules
{
    private sealed class AssetAnalysis(AnalysisInput input, List<AnalysisFinding> findings)
    {
        internal void Check(AssetKind kind, string path, int? line, string resource, string? block = null)
        {
            try
            {
                var size = input.Asset(kind, resource);
                if (!size.Exists)
                    Add(kind == AssetKind.Script ? AnalysisSeverity.Warning : AnalysisSeverity.Error,
                        "KNE302", "Не найден ресурс с буквальным путём: " + resource);
                else if (kind == AssetKind.Audio)
                {
                    // Report missing files first and unsupported formats as warnings.
                    // Resolve would reject the format before checking existence.
                    string extension = Path.GetExtension(resource);
                    if (!size.SupportedAudio)
                        Add(AnalysisSeverity.Warning, "KNE321", "Неподдерживаемый формат аудио: " + resource);
                    else if (extension.Equals(".wav", StringComparison.OrdinalIgnoreCase))
                        Add(AnalysisSeverity.Information, "KNE704", "Используется WAV вместо MP3: " + resource);
                }
                else if (kind == AssetKind.Image)
                {
                    if (size.Width > 4096 || size.Height > 4096)
                        Add(AnalysisSeverity.Warning, "KNE325", $"Изображение {size.Width}×{size.Height} превышает 4096 пикселей по одной из сторон: {resource}");
                }
            }
            catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
            { Add(AnalysisSeverity.Error, "KNE204", "Недопустимый путь ресурса «" + resource + "»: " + error.Message); }

            void Add(AnalysisSeverity severity, string code, string message) =>
                findings.Add(new(severity, code, path, line, message, block));
        }
    }

    private static void AnalyzeGameOptions(JsonElement options, string path, List<AnalysisFinding> findings)
    {
        if (options.TryGetProperty("rollback_depth", out var depth) && depth.ValueKind == JsonValueKind.Number &&
            depth.TryGetInt32(out int count) && count > 500)
            findings.Add(new(AnalysisSeverity.Warning, "KNE324", path, null,
                "Глубина отката больше 500. Сохранения могут занимать больше места."));
        if (options.TryGetProperty("auto_save", out var autosave) && autosave.ValueKind == JsonValueKind.False)
            findings.Add(new(AnalysisSeverity.Information, "KNE708", path, null, "Автосохранение отключено."));
    }

    // A ShaderContainer inside a scene activates an effect. Only in a
    // shader document does it describe a data-flow node with input pins.
    private static bool IsShaderData(GraphDocumentData graph, GraphNodeData node) =>
        ShaderCommands.IsShader(node.Kind) && (graph.IsShader || node.Kind != ScriptNodeKind.ShaderContainer);

    private static bool CheckShaderTopology(GraphDocumentData graph, string path, List<AnalysisFinding> findings, CancellationToken token)
    {
        var nodes = graph.GetNodes().Where(node => IsShaderData(graph, node)).ToDictionary(node => node.Id, StringComparer.Ordinal);
        bool output = nodes.Values.Any(node => node.Kind == ScriptNodeKind.ShaderOutput);
        if (!output) findings.Add(new(AnalysisSeverity.Error, "KNE502", path, null, "В шейдере нет Fragment Output."));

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
        findings.Add(new(AnalysisSeverity.Error, "KNE503", path, null, "Цикл значений в шейдерном графе.", blocked));
        return false;
    }
}
