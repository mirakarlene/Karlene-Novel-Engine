// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE;

internal enum AssetKind { Image, Audio, Script }
internal readonly record struct AssetFacts(bool Exists, int Width = 0, int Height = 0);
internal sealed record GraphicsFacts(string Proxy, string Label, string Backend, int Samples);

// Paths are project-relative and use '/'. No reader, stream, plugin instance or
// decoder crosses this boundary. A null document means the byte limit was hit.
internal interface IAnalysisInput
{
    string Name { get; }
    IReadOnlyList<string> Warnings { get; }
    IEnumerable<string> Documents { get; }
    Task<ProjectConfiguration> ReadConfigurationAsync(CancellationToken token);
    IEnumerable<string> EntryErrors(ProjectConfiguration configuration);
    GraphicsFacts Graphics();
    Task<string?> ReadAsync(string path, CancellationToken token);
    AssetFacts Asset(AssetKind kind, string resource);
    (string Target, string Screen) CheckShader(string path, VisualScript graph);
    IEnumerable<PluginDiagnostic> Validate(VisualScript graph);
    Task<SyntaxCheckResult> CheckSyntaxAsync(string prepared, CancellationToken token);
    void RecordCode(string path, string prepared, CancellationToken token);
    void RecordGraph(string path, VisualScript graph, IReadOnlyDictionary<string, int>? lines, CancellationToken token);
}
