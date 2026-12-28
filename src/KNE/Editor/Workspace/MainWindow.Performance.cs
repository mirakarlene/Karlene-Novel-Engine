// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;

namespace KNE;

public partial class MainWindow
{
    private async void ProjectParameters_Click(object sender, RoutedEventArgs e)
    {
        if (currentProject is not { } project) return;
        await RunOperationAsync(async () =>
        {
            var window = new ProjectParametersWindow(project, settings.ProjectsStoragePath) { Owner = this, ExternalEditorPath = settings.EditorPath }; EditorTheme.Apply(window, settings.Theme);
            bool? saved = window.ShowDialog();
            if (window.DeletionRequested) await DeleteCurrentProjectAsync(project);
            else if (saved == true) { RefreshOpenGamePerformance(project.Path); await OpenProjectAsync(project.Path); QueueProjectBackup(); }
        }, "Параметры проекта…");
    }
    private async void SceneParameters_Click(object sender, RoutedEventArgs e)
    {
        if (currentProject is not { } project) return;
        await RunOperationAsync(async () =>
        {
            var window = new SceneParametersWindow(project) { Owner = this }; EditorTheme.Apply(window, settings.Theme);
            window.ValidateWrites = ValidateSceneWrites;
            if (window.ShowDialog() == true) { RefreshOpenGamePerformance(project.Path); await OpenProjectAsync(project.Path); QueueProjectBackup(); }
        }, "Параметры сцены…");
    }
    internal void ValidateSceneWrites(IReadOnlyList<string> paths)
    {
        var affected = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (OpenEditors.Any(editor => editor.HasUnsavedChanges && editor.Document != null && affected.Contains(editor.Document.FilePath)))
            throw new InvalidOperationException("Сохраните открытые сценарии перед переименованием функции сцены.");
    }

#if KNE_LIDARA_HOST
    // Keep watchers, command exclusion, backup and live performance reload
    // under the workspace lifetime, including while the SDL owner is hidden.
    internal Task EditParametersAsync(bool scene,Func<ProjectInfo,Task<ParameterResult>> edit)
    {
        if (currentProject is not {} project || ShellBusy) return Task.CompletedTask;
        return RunOperationAsync(async () =>
        {
            var result=await edit(project);
            if (closed || currentProject!=project) return;
            if (result==ParameterResult.Delete && !scene) await DeleteCurrentProjectAsync(project);
            if (result==ParameterResult.Saved)
            {
                RefreshOpenGamePerformance(project.Path);
                await OpenProjectAsync(project.Path);
                QueueProjectBackup();
            }
        },scene ? "Параметры сцены…" : "Параметры проекта…");
    }
    internal enum ParameterResult { Cancel,Saved,Delete }
#endif

    private void RefreshOpenGamePerformance(string path)
    {
        RemoveExitedPlaytests();
        foreach (var test in projectPlaytests.Where(test => test.ProjectPath.Equals(path, StringComparison.OrdinalIgnoreCase)))
            test.Send("performance");
        if (Application.Current == null) return;
        foreach (var game in Application.Current.Windows.OfType<IPlayerWindow>().Where(game => game.ProjectPath.Equals(path, StringComparison.OrdinalIgnoreCase)).ToArray()) game.ReloadPerformanceSettings();
    }
    private async Task DeleteCurrentProjectAsync(ProjectInfo project)
    {
        // The modal dialog already required explicit confirmation and 72 further clicks.
        foreach (var test in projectPlaytests.Where(test => test.ProjectPath.Equals(project.Path, StringComparison.OrdinalIgnoreCase)).ToArray())
            await test.CloseAsync(lifetime.Token);
        RemoveExitedPlaytests();
        await previews.CloseAsync(project.Path);
        if (Application.Current != null)
        {
            foreach (var game in Application.Current.Windows.OfType<IPlayerWindow>().Where(game => game.ProjectPath.Equals(project.Path, StringComparison.OrdinalIgnoreCase)).ToArray()) await game.CloseForProjectDeletionAsync();
            foreach (var testing in Application.Current.Windows.OfType<SceneTestingWindow>().Where(window => window.ProjectPath.Equals(project.Path, StringComparison.OrdinalIgnoreCase)).ToArray()) await testing.CloseForProjectDeletionAsync();
            foreach (var shader in Application.Current.Windows.OfType<ShaderPreviewWindow>().Where(window => window.ProjectPath.Equals(project.Path, StringComparison.OrdinalIgnoreCase)).ToArray()) await shader.CloseForProjectDeletionAsync();
        }
        monitor?.Dispose(); monitor = null; monitoredPath = null;
        try { await ProjectMaintenance.DeleteAsync(project, lifetime.Token); }
        catch { await OpenProjectAsync(project.Path); throw; }
        ClearEditorTabs();
        ReloadApplicationPlugins();
        FilesDataGrid.ItemsSource = null; ProjectFilesTree.ItemsSource = null;
        pendingRefresh = false; settings.ForgetProject(project.Path);
        await settingsStore.SaveAsync(settings); await RefreshStoredProjectsAsync();
        ShowPanel(WelcomePanel); OperationStatus.Text = "Проект удалён.";
    }
}
