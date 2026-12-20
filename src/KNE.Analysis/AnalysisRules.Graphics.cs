// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;

namespace KNE.Analysis;

public static partial class AnalysisRules
{
    private static void AnalyzeGraphics(AnalysisInput input, List<AnalysisFinding> findings)
    {
        const string path = "engine/performance.json";
        try
        {
            var settings = input.Graphics();
            if (settings.Proxy == "veldrid" || settings.Samples == 0) return;
            string label = settings.Label;
            string message = settings.Proxy == "skia" && settings.Backend == "cpu"
                ? $"{label} в режиме CPU не поддерживает MSAA. Для подготовки графики будет использован Veldrid."
                : $"{label} требует поддержки MSAA ×{settings.Samples} в OpenGL. Если драйвер её не предоставляет, KNE перейдёт на Veldrid.";
            findings.Add(new(AnalysisSeverity.Warning, "KNE306", path, null, message));
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            findings.Add(new(AnalysisSeverity.Error, "KNE009", path, null, error.Message));
        }
    }

    private static void AnalyzeShaderReachability(GraphDocumentData graph, string path, List<AnalysisFinding> findings)
    {
        var nodes = graph.GetNodes().Where(node => IsShaderData(graph, node)).ToDictionary(node => node.Id, StringComparer.Ordinal);
        var pending = new Stack<GraphNodeData>(nodes.Values.Where(node => node.Kind == ScriptNodeKind.ShaderOutput));
        var reachable = new HashSet<string>(StringComparer.Ordinal);
        while (pending.TryPop(out var node))
        {
            if (!reachable.Add(node.Id) || node.Shader == null) continue;
            foreach (var link in node.Shader.Inputs.Values)
                if (nodes.TryGetValue(link.Node, out var input)) pending.Push(input);
        }
        foreach (var node in nodes.Values.Where(node => !reachable.Contains(node.Id)))
            findings.Add(new(AnalysisSeverity.Warning, "KNE304", path, null,
                "Шейдерный блок не связан с выходом Fragment Output.", node.Id));
    }
}
