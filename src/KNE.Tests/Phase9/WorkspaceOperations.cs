// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using KNE.Editor.UI;
using KNE.Graphics.Sdl;

namespace KNE.Tests.Phase9;

internal sealed partial class WorkspaceHost
{
    private ShellAnalysis? analysis;
    private bool AcceptCancellation => Modal==null && Active && !disposed && Host.Panel.Running &&
        workspace.CanCancelOperation && !workspace.ShellClosed;

    private async Task AnalyzeAsync()
    {
        if (await workspace.AnalyzeShellAsync() is not {} completed || completed.Project.IsCancellationRequested) return;
        analysis = completed;
        var result = completed.Result;
        var summary = $"Ошибок: {result.ErrorCount}     Предупреждений: {result.WarningCount}     Сообщений: {result.InformationCount}";
        // Use a fresh identity on refresh so queued UIA requests cannot navigate
        // to an unrelated diagnostic which now occupies the same row.
        Host.Panel.PresentAnalysis(new("analysis-"+(++serial),summary,result.Findings.Select(issue =>
        {
            string level = issue.Severity switch
            {
                ProjectDiagnosticSeverity.Error => "Ошибка",
                ProjectDiagnosticSeverity.Warning => "Предупреждение",
                _ => "Сообщение"
            };
            string position = issue.File + (issue.Line is {} line ? $":{line}" : "") +
                (issue.BlockId is {} id ? " · блок "+id : "");
            return new FindingRow(level,issue.Code,position,issue.Message);
        }).ToArray()));
    }

    private async Task GoToAsync(string? path)
    {
        if (analysis == null || path == null || Host.Panel.Analysis is not {} page) return;
        string prefix = $"finding/{page.Id}/";
        if (path.StartsWith(prefix,StringComparison.Ordinal) && int.TryParse(path.AsSpan(prefix.Length),out int index))
            await workspace.OpenFindingAsync(analysis,index);
    }

    private bool OperationInput(WindowInput input)
    {
        if (input.Action == WindowAction.Key && !input.Repeat)
        {
            if (input.Key == WindowKey.Escape) workspace.CancelOperation();
            else if (input.Key == WindowKey.Tab) Host.Panel.Focus("cancel");
            else if (input.Key is WindowKey.Enter or WindowKey.Space && Host.Panel.Focused == "cancel")
                workspace.CancelOperation();
        }
        // Only the cancel button remains hit-testable in this frame.
        return input.Action is not (WindowAction.Blur or WindowAction.Focus or WindowAction.Press or WindowAction.Release);
    }

    private async Task PumpOperationAsync()
    {
        // SyncAsync runs on the same STA as WPF. Continue serving SDL while
        // waiting for tools, without allowing another workspace command.
        try
        {
            while (Active && !disposed && !pending.IsCompleted && workspace.CanCancelOperation)
            {
                // The modal loop already pumps the parent while a review is open.
                if (Modal!=null) { await Task.WhenAny(pending,Task.Delay(16)); continue; }
                Host.Panel.Progress(true,workspace.OperationStatus.Text,true);
                Host.Pump();
                Host.Draw();
                await Task.WhenAny(pending,Task.Delay(16));
            }
            if (Active && !disposed && Host.Panel.Running && !pending.IsCompleted)
            {
                Host.Panel.Progress(true,workspace.OperationStatus.Text,false);
                Host.Draw();
            }
            await pending;
        }
        finally
        {
            if (!disposed && host?.Panel.Running == true)
                host.Panel.Progress(false,workspace.OperationStatus.Text,false);
        }
    }
}
#endif
