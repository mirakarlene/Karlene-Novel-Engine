// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace KNE;

public partial class MainWindow
{
    private async void BtnBuildRelease_Click(object sender, RoutedEventArgs e) => await BuildReleaseAsync();

    private Task BuildReleaseAsync() =>
        RunProjectOperationAsync("Сборка релиза…", async (project, token) =>
        {
            await SaveAllEditorsAsync();
            var analysis = await ProjectAnalyzer.AnalyzeAsync(project.Path, token);
            token.ThrowIfCancellationRequested();
            if (analysis.RequiresBuildConfirmation)
            {
#if KNE_LIDARA_HOST
                bool accepted = ShellRelease != null ? await ShellRelease(analysis) :
                    new ReleaseAnalysisWindow(this, settings.Theme, analysis).ShowDialog() == true;
#else
                bool accepted = new ReleaseAnalysisWindow(this, settings.Theme, analysis).ShowDialog() == true;
#endif
                token.ThrowIfCancellationRequested();
                // Only warnings can be waived, even by a custom dialog.
                if (!accepted || analysis.ErrorCount > 0)
                {
                    OperationStatus.Text = analysis.ErrorCount > 0 ? "Сборка остановлена из-за ошибок проекта." : "Сборка отменена.";
                    return;
                }
            }
            var options = ProjectBuildSettingsStore.Load(project.Path);
            var loaded = await ProjectLoader.LoadProjectAsync(project.Path, token);
            if (options.GameId == "" || string.IsNullOrWhiteSpace(options.ReleasePath))
            {
                if (string.IsNullOrWhiteSpace(options.ReleasePath))
                    options.ReleasePath = ProjectBuildSettings.DefaultOutput(project.Path, settings.ProjectsStoragePath);
                await ProjectBuildSettingsStore.SaveCheckedAsync(project.Path, options, ProjectExeMetadata.From(options), token: token);
                options = ProjectBuildSettingsStore.Load(project.Path);
            }
            var built = await new GameBuildExporter().BuildAsync(loaded, options, options.ReleasePath,
                log: BuildProgress(token), token: token);
            OperationStatus.Text = "Готово: " + (built.Package ?? built.Executable);
            notifications.Add(new("build", "Релизная сборка завершена: " + project.Title, Critical: true));
        });

    private sealed class RemoteDebugTab;
    private readonly List<ProjectPlaytest> projectPlaytests = [];
    private void RemoveExitedPlaytests()
    {
        foreach (var playtest in projectPlaytests.Where(test => test.HasExited).ToArray())
        {
            projectPlaytests.Remove(playtest);
            playtest.Dispose();
        }
    }

    private async Task RunConfiguredProjectAsync(ProjectInfo project, CancellationToken token)
    {
        var options = ProjectBuildSettingsStore.Load(project.Path);
        if (options.TestMode == "vm")
        {
            RemoveExitedPlaytests();
            projectPlaytests.Add(await previews.StartProjectAsync(project.Path, this, token));
            return;
        }
        OperationStatus.Text = "Сборка тестового проекта…";
        RemoteDebugView? debug = null;
        if (options.TestMode == "remote_debug") debug = OpenRemoteDebug(project);
        try
        {
            var build = await new GameBuildExporter().BuildAsync(project, options, options.TestPath, test: true,
                log: BuildProgress(token), token: token);
            token.ThrowIfCancellationRequested();
            notifications.Add(new("build", "Тестовая сборка завершена: " + project.Title, Critical: true));
            var start = new ProcessStartInfo(build.Executable) { UseShellExecute = false, WorkingDirectory = System.IO.Path.GetDirectoryName(build.Executable)!, WindowStyle = ProcessWindowStyle.Normal };
            // A release executable exposes no listening port; only this explicit editor launch enables the worker's JSON client.
            start.Environment.Remove(RemoteDebugConnection.EnvironmentName);
            if (debug != null) start.Environment[RemoteDebugConnection.EnvironmentName] = debug.Connection.PipeName;
            windows.StartTestBuild(start);
        }
        catch { if (debug != null) await CloseRemoteDebugAsync(debug); throw; }
    }

    private RemoteDebugView OpenRemoteDebug(ProjectInfo project)
    {
        var definition = new RemoteDebugTab(); var view = new RemoteDebugView(project) { Tag = definition };
        var tab = new TabItem { Tag = definition, ToolTip = "JSON Remote Debug · " + project.Title };
        var header = new StackPanel { Orientation = Orientation.Horizontal }; header.Children.Add(new TextBlock { Text = "Remote Debug", VerticalAlignment = VerticalAlignment.Center, Margin = new(4, 0, 8, 0) });
        var close = new Button { Content = "×", Padding = new(5, 0, 5, 0), ToolTip = "Отключить отладчик; игра продолжит работу" };
        close.Click += async (_, args) => { args.Handled = true; await CloseRemoteDebugAsync(view); }; header.Children.Add(close); tab.Header = header;
        view.SourceRequested += place => _ = RunOperationAsync(async () =>
        {
            if (!Session.IsCurrentProject(project) || !EditorWorkspace.Children.Contains(view)) return;
            await OpenScriptAsync(PathSafety.ResolveRelative(project.Path, place.File));
            if (!EditorWorkspace.Children.Contains(view)) return;
            if (place.NodeId != null) ActiveEditor.NavigateToBlock(place.NodeId); else ActiveEditor.NavigateToSceneLine(place.Line);
        }, "Открытие места остановки");
        EditorWorkspace.Children.Add(view); AttachView(Session.OpenTool(Workspaces.TabKind.RemoteDebug), tab);
        DocumentTabs.SelectedItem = tab; ShowActiveEditor(); return view;
    }
    private async Task CloseRemoteDebugAsync(RemoteDebugView view)
    {
        var tab = tabViews.Values.FirstOrDefault(item => ReferenceEquals(item.Tag, view.Tag));
        if (tab != null) RemoveWorkspaceTab(tab);
        EditorWorkspace.Children.Remove(view); ShowActiveEditor(); await view.DisposeAsync();
    }
}
