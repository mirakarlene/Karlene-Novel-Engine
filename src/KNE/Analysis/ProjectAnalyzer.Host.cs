// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.IO;
using System.Text;

namespace KNE;

public static partial class ProjectAnalyzer
{
    public static Task<ProjectAnalysisResult> AnalyzeAsync(string projectRoot, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectRoot);
        return Task.Run(() => AnalyzeSavedAsync(projectRoot, cancellationToken), cancellationToken);
    }

    private static async Task<ProjectAnalysisResult> AnalyzeSavedAsync(string root, CancellationToken token)
    {
        await using var input = new SavedAnalysisInput(root, token);
        var result = await AnalyzeInputsAsync(input, token).ConfigureAwait(false);
        var findings = result.Findings.ToArray();
        try
        {
            token.ThrowIfCancellationRequested();
            var frames = input.FinishFrames(token);
            token.ThrowIfCancellationRequested();
            if (frames == null) return result;
            // Index once for large graphs with many findings on the same nodes.
            var byBlock = frames.Entries.Where(e => e.NodeId != null)
                .ToLookup(e => e.NodeId!, StringComparer.Ordinal);
            for (int i = 0; i < findings.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var finding = findings[i];
                FrameIdentity? frame = finding.BlockId is { } node
                    ? byBlock[node].FirstOrDefault(e => e.File.Equals(finding.File, StringComparison.OrdinalIgnoreCase))?.Identity
                    : frames.Resolve(finding.File, finding.Line);
                findings[i] = finding with { Frame = frame };
            }
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Invalid source documents already have their own diagnostics. A broken ID registry is a separate issue.
            if (error.Message.Contains("frame-ids.json", StringComparison.OrdinalIgnoreCase))
            {
                var issue = new ProjectDiagnostic(ProjectDiagnosticSeverity.Error, "KNE008", "engine/frame-ids.json", JsonLine(error), error.Message);
                findings = OrderFindings(findings.Append(issue));
            }
        }
        token.ThrowIfCancellationRequested();
        return result with { Findings = findings };
    }

    public static async Task<string> SaveReportAsync(string projectRoot, ProjectAnalysisResult result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        cancellationToken.ThrowIfCancellationRequested();
        string root = PathSafety.NormalizeDirectory(projectRoot);
        string directory = PathSafety.ResolveRelative(root, "reports");
        Directory.CreateDirectory(directory);
        PathSafety.RejectLinks(directory);
        string name = "project-analysis-" + result.OccurredAt.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N") + ".txt";
        string target = PathSafety.ResolveRelative(root, "reports/" + name);
        string temporary = PathSafety.ResolveRelative(root, "reports/.analysis-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await File.WriteAllTextAsync(temporary, result.ToText(), new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, target);
            return target;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
