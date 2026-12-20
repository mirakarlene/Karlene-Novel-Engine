// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE.Analysis;

public enum AnalysisSeverity { Warning, Error, Information }
public sealed record AnalysisFinding(AnalysisSeverity Severity, string Code, string File, int? Line,
    string Message, string? BlockId = null);
public sealed record AnalysisStatistics(int Dialogues, int DialogueWords, int Characters,
    int ScenarioBlocks, int KrlLines, int LuaLines, int VisualLuaBlocks);
public sealed record AnalysisReport(string ProjectName, IReadOnlyList<AnalysisFinding> Findings, AnalysisStatistics Statistics);

public sealed record AnalysisProject(string Name, string? DefaultLanguage, IReadOnlyList<string> EntryFiles,
    IReadOnlyList<string> EntryErrors, string? VersionError = null);
public enum AssetKind { Image, Audio, Script }
public readonly record struct AssetFacts(bool Exists, int Width = 0, int Height = 0, bool SupportedAudio = true);
public sealed record GraphicsFacts(string Proxy, string Label, string Backend, int Samples);
public readonly record struct NodeFacts(IReadOnlyList<GraphOption> Options, CharacterData? Character, string? Texture);
public sealed record ValidationIssue(string Message, string? NodeId = null, bool IsError = false);
public readonly record struct SyntaxResult(string? Error = null, int? Line = null);

/// <summary>One sequential scan. Implementations supply project-relative paths with '/' separators
/// and a stable snapshot of each graph until the scan completes. Never execute the supplied Lua.</summary>
public abstract class AnalysisInput
{
    public abstract string Name { get; }
    public virtual IReadOnlyList<string> Warnings => [];
    public abstract IEnumerable<string> Documents { get; }
    public abstract Task<AnalysisProject> ReadConfigurationAsync(CancellationToken token);
    public abstract GraphicsFacts Graphics();
    /// <summary>Return null for a document exceeding the 8 MiB limit. Throw IOException for a read failure.</summary>
    public abstract Task<string?> ReadAsync(string path, CancellationToken token);
    public abstract AssetFacts Asset(AssetKind kind, string resource);

    // Hosts with a richer node type override both methods. No JSON round trip
    // or second mutable copy is needed to examine the host's parsed revision.
    public virtual GraphDocumentData ParseGraph(string text) => GraphDocument.Parse(text);
    public virtual NodeFacts Describe(GraphNodeData node)
    {
        var command = (GraphNode)node;
        return new(command.Options, command.Character, command.Ui?.Texture);
    }

    public virtual string SystemTitle(ScriptNodeKind kind) => kind.ToString();
    public virtual IEnumerable<ValidationIssue> Validate(GraphDocumentData graph) => [];
    public abstract (string Target, string Screen) CheckShader(string path, GraphDocumentData graph);
    /// <summary>Supply generated Lua for a scene or Visual Lua draft. The host may also retain its node map.</summary>
    public abstract string Compile(string path, GraphDocumentData graph, CancellationToken token);
    public abstract string CompileCalculation(GraphNodeData node);
    /// <summary>Remove any host-specific initialization declaration without shifting line numbers.</summary>
    public virtual string StripDeclaration(string text) => text;
    public abstract Task<SyntaxResult> CheckSyntaxAsync(string path, string prepared, CancellationToken token);
}
