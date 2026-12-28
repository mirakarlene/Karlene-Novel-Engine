// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_HOST
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace KNE;

internal sealed record ShellAnalysis(CancellationToken Project, ProjectAnalysisResult Result, string Report,
    IReadOnlyDictionary<string,byte[]> Sources)
{
    internal static byte[] Stamp(string source) => SHA256.HashData(Encoding.UTF8.GetBytes(source));
}

public partial class MainWindow
{
    internal async Task<ShellAnalysis?> AnalyzeShellAsync()
    {
        ShellAnalysis? completed = null;
        await RunProjectOperationAsync("Анализ проекта без запуска…", (project, token) =>
        {
            // Stamp exactly the text the rules saw, before the report is written.
            // A second read after analysis could silently accept an external edit.
            var stamps = new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
            return AnalyzeAndReportAsync(project, token,
                (result, report) => completed = new(Session.ProjectCancellation, result, report, stamps),
                (file, text) =>
                {
                    if (ScriptPaths.IsCodePath(file) || ScriptPaths.IsGraphPath(file))
                        stamps[file] = ShellAnalysis.Stamp(text);
                });
        });
        return completed;
    }

    internal Task OpenFindingAsync(ShellAnalysis analysis, int index) =>
        RunProjectOperationAsync("Переход к диагностике…", async (project, token) =>
        {
            const string stale = "Исходник изменился. Повторите анализ проекта.";
            if (analysis.Project != Session.ProjectCancellation ||
                (uint)index >= (uint)analysis.Result.Findings.Count) return;
            var issue = analysis.Result.Findings[index];
            if (!analysis.Sources.TryGetValue(issue.File, out var stamp))
            {
                OperationStatus.Text = issue.File + " · " + issue.Message;
                return;
            }
            var path = PathSafety.ResolveRelative(project.Path, issue.File);
            bool Dirty() => OpenEditors.Any(e => string.Equals(e.Document?.FilePath, path,
                StringComparison.OrdinalIgnoreCase) && e.HasUnsavedChanges);
            try
            {
                if (Dirty() || !File.Exists(path) || new FileInfo(path).Length > ProjectSources.Limit ||
                    !ShellAnalysis.Stamp(await File.ReadAllTextAsync(path, token)).SequenceEqual(stamp))
                {
                    OperationStatus.Text = stale;
                    return;
                }
                // A clean open tab can itself predate an external replacement.
                if (Session.FindDocument(path)?.Document is {} open) await open.CheckCurrentAsync(token);
                token.ThrowIfCancellationRequested();
                await OpenScriptAsync(path);
                if (ActiveEditor.Document is not {} document || document != Session.FindDocument(path)?.Document) return;
                await document.CheckCurrentAsync(token);
                token.ThrowIfCancellationRequested();
                if (Dirty()) { OperationStatus.Text = stale; return; }
                if (document.IsVisual && issue.BlockId is {} id)
                {
                    if (!ActiveEditor.NavigateToBlock(id)) { OperationStatus.Text = stale; return; }
                }
                else if (issue.Line is {} line) ActiveEditor.NavigateToSceneLine(line);
                OperationStatus.Text = issue.Code + " · " + issue.Message;
            }
            catch (IOException) { OperationStatus.Text = stale; }
        });
}
#endif
