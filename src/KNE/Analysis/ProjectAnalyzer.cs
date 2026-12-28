// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.IO;
using System.Text;
using KNE.Analysis;

namespace KNE;

public enum ProjectDiagnosticSeverity { Warning, Error, Information }

public sealed record ProjectDiagnostic(ProjectDiagnosticSeverity Severity, string Code, string File, int? Line,
    string Message, string? BlockId = null, FrameIdentity? Frame = null);

public sealed record ProjectAnalysisResult(string ProjectName, DateTimeOffset OccurredAt, IReadOnlyList<ProjectDiagnostic> Findings)
{
    public ProjectAnalysisStatistics Statistics { get; init; } = new();
    public int ErrorCount => Findings.Count(f => f.Severity == ProjectDiagnosticSeverity.Error);
    public int WarningCount => Findings.Count(f => f.Severity == ProjectDiagnosticSeverity.Warning);
    public int InformationCount => Findings.Count(f => f.Severity == ProjectDiagnosticSeverity.Information);
    internal bool RequiresBuildConfirmation => ErrorCount + WarningCount > 0;

    public string ToText()
    {
        var text = new StringBuilder("Анализ проекта KNE\nПроект: ").Append(ProjectName)
            .Append("\nВремя: ").Append(OccurredAt.ToString("O", CultureInfo.InvariantCulture))
            .Append("\nОшибок: ").Append(ErrorCount).Append(", предупреждений: ").Append(WarningCount)
            .Append(", сообщений: ").Append(InformationCount)
            .Append("\nРеплик: ").Append(Statistics.Dialogues).Append(", слов в репликах: ").Append(Statistics.DialogueWords)
            .Append(", персонажей: ").Append(Statistics.Characters)
            .Append("\nБлоков .knegraph и .kneshader: ").Append(Statistics.ScenarioBlocks)
            .Append(", строк .krl: ").Append(Statistics.KrlLines)
            .Append(", строк .lua: ").Append(Statistics.LuaLines)
            .Append(", блоков .vlua: ").Append(Statistics.VisualLuaBlocks)
            .Append("\n\nСценарии не запускались. Предупреждения — статические эвристики, а не доказательство ошибки.\n")
            .Append("Динамические пути, вычисляемые переходы и значения переменных требуют проверки в игре.\n\n");
        foreach (var item in Findings)
            text.Append(item.Severity switch
                {
                    ProjectDiagnosticSeverity.Error => "ОШИБКА ",
                    ProjectDiagnosticSeverity.Warning => "ПРЕДУПРЕЖДЕНИЕ ",
                    _ => "СООБЩЕНИЕ "
                })
                .Append(item.Code).Append(" | ").Append(item.File)
                .Append(item.Line is { } number ? ":" + number.ToString(CultureInfo.InvariantCulture) : "")
                .Append(item.BlockId is { } block ? " | блок " + block : "")
                .Append(item.Frame is { } frame ? " | фрейм сцены " + frame.SceneFrameId + ", игры " + frame.GlobalFrameId : "")
                .Append(" | ").AppendLine(item.Message);
        if (Findings.Count == 0) text.AppendLine("Статические проверки не обнаружили проблем.");
        return text.ToString();
    }
}

public sealed record ProjectAnalysisStatistics(int Dialogues = 0, int DialogueWords = 0, int Characters = 0,
    int ScenarioBlocks = 0, int KrlLines = 0, int LuaLines = 0, int VisualLuaBlocks = 0);

/// <summary>Static diagnostics over saved sources; game scripts are not executed. Registered extension validators run trusted plugin code.</summary>
public static partial class ProjectAnalyzer
{
    public static Task<ProjectAnalysisResult> AnalyzeAsync(string projectRoot, CancellationToken cancellationToken = default) =>
        AnalyzeSourcesAsync(projectRoot, cancellationToken, null);

    internal static Task<ProjectAnalysisResult> AnalyzeSourcesAsync(string projectRoot, CancellationToken cancellationToken,
        Action<string,string>? observe)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectRoot);
        return Task.Run(() => AnalyzeSavedAsync(projectRoot, cancellationToken, observe), cancellationToken);
    }

    private static async Task<ProjectAnalysisResult> AnalyzeSavedAsync(string root, CancellationToken token, Action<string,string>? observe)
    {
        await using var input = new SavedAnalysisInput(root, token) { ObserveSource = observe };
        var result = await AnalysisRules.AnalyzeAsync(input, token).ConfigureAwait(false);
        var findings = result.Findings;
        FrameCatalog? frames = null;
        token.ThrowIfCancellationRequested();
        try { frames = input.FinishFrames(token); }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Invalid documents already have diagnostics. A damaged ID registry
            // contributes a separate issue at its original sort position.
            if (error.Message.Contains("frame-ids.json", StringComparison.OrdinalIgnoreCase))
            {
                var issue = new AnalysisFinding(AnalysisSeverity.Error, "KNE008", "engine/frame-ids.json",
                    AnalysisRules.JsonLine(error), error.Message);
                findings = AnalysisRules.OrderFindings(findings.Append(issue));
            }
        }

        token.ThrowIfCancellationRequested();
        var byBlock = frames?.Entries.Where(e => e.NodeId != null).ToLookup(e => e.NodeId!, StringComparer.Ordinal);
        var diagnostics = new ProjectDiagnostic[findings.Count];
        for (int i = 0; i < findings.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var finding = findings[i];
            FrameIdentity? frame = finding.BlockId is { } node
                ? byBlock?[node].FirstOrDefault(e => e.File.Equals(finding.File, StringComparison.OrdinalIgnoreCase))?.Identity
                : frames?.Resolve(finding.File, finding.Line);
            var severity = finding.Severity switch
            {
                AnalysisSeverity.Error => ProjectDiagnosticSeverity.Error,
                AnalysisSeverity.Warning => ProjectDiagnosticSeverity.Warning,
                AnalysisSeverity.Information => ProjectDiagnosticSeverity.Information,
                _ => throw new ArgumentOutOfRangeException(nameof(finding.Severity))
            };
            diagnostics[i] = new(severity, finding.Code, finding.File, finding.Line, finding.Message, finding.BlockId, frame);
        }
        var stats = result.Statistics;
        return new(result.ProjectName, DateTimeOffset.Now, diagnostics)
        {
            Statistics = new(stats.Dialogues, stats.DialogueWords, stats.Characters, stats.ScenarioBlocks,
                stats.KrlLines, stats.LuaLines, stats.VisualLuaBlocks)
        };
    }
}
