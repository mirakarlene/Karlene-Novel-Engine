// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE;

public partial class MainWindow
{
    private CancellationTokenSource? activeOperation;
    private bool keepProjectResult;

    // RunOperationAsync owns the busy flag and handles errors for both shells.
    // A project switch invalidates the command even if the window stays open.
    private Task RunProjectOperationAsync(string status, Func<ProjectInfo,CancellationToken,Task> operation)
    {
        if (currentProject is not {} project) return Task.CompletedTask;
        return RunOperationAsync(async () =>
        {
            using var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, Session.ProjectCancellation);
            activeOperation = source;
            keepProjectResult = true;
            try { await operation(project, source.Token); }
            finally { activeOperation = null; }
        }, status);
    }

    private Action<string> BuildProgress(CancellationToken token) => line => Dispatcher.BeginInvoke(() =>
    {
        // Tool output can arrive after cancellation or after a new command started.
        if (!closed && activeOperation?.Token == token && !token.IsCancellationRequested)
            OperationStatus.Text = line;
    });

    internal bool CanCancelOperation => activeOperation is { IsCancellationRequested: false };
    internal void CancelOperation()
    {
        if (!CanCancelOperation) return;
        OperationStatus.Text = "Отмена операции…";
        activeOperation!.Cancel();
    }
}
