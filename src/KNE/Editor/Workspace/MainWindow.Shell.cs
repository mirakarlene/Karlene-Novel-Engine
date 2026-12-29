// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_HOST
using System.IO;
using System.Windows;
using System.Windows.Input;

namespace KNE;

public partial class MainWindow
{
    internal event Action? FilesRequested;
    internal bool ShellNativeCode { get; set; }
    internal Func<ProjectInfo,Task<RemoteDebugConnection>>? ShellDebug { get; set; }
    internal Func<RemoteDebugConnection,Task>? ShellDebugFailed { get; set; }
    internal void ShellLegacy()
    {
        ShellNativeCode=false;
        foreach(var editor in OpenEditors) editor.ReturnToLegacy();
    }

    internal void ShellFilesView() => ShowFileBrowser();

    internal async Task ShellLocationAsync(ProjectInfo project,PreviewLocation location)
    {
        if (!Session.IsCurrentProject(project)) return;
        await OpenScriptAsync(PathSafety.ResolveRelative(project.Path,location.File));
        if (!Session.IsCurrentProject(project)) return;
        if (location.NodeId!=null) ActiveEditor.NavigateToBlock(location.NodeId);
        else ActiveEditor.NavigateToSceneLine(location.Line);
    }
    internal Func<ProjectAnalysisResult,Task<bool>>? ShellRelease { get; set; }
    internal Func<string,Task>? ShellOperationError { get; set; }

    // The form publishes once and returns the committed path. Only the
    // workspace knows how to refresh the project and reopen a code document.
    internal Task ShellImportAsync(Func<ProjectInfo,CancellationToken,Task<(string Path,bool Script)?>> import) =>
        RunProjectOperationAsync("Импорт файла…",async (project,token) =>
        {
            if (await import(project,token) is not {} result)
            {
                OperationStatus.Text = "Импорт отменён.";
                return;
            }
            await FinishImportAsync(project);
            if (result.Script) await OpenScriptAsync(result.Path);
        });

    internal Task EditTranslationsAsync(Func<ProjectInfo,IReadOnlyDictionary<string,string>,CancellationToken,Task> edit) =>
        RunProjectOperationAsync("Чтение диалогов…", (project,token) => edit(project,TranslationSources(),token));
    internal bool ShellClosed => closed;
    internal bool ShellBusy => busy || checkingClose || SessionClock.IsOnBreak ||
        OwnedWindows.Cast<Window>().Any(w => w.IsVisible);
    // v1 can register a command or a tab dynamically. An empty toolbar does
    // not prove portability. A failed load is not an empty inventory either.
    internal IReadOnlyList<PluginDescriptor>? ShellRequirements =>
        applicationPluginLoadError != null ? null : editorPlugins?.EditorRequirements ?? [];
    internal bool ShellHome => WelcomePanel.Visibility == Visibility.Visible;
    internal bool ShellFiles => ProjectPanel.Visibility == Visibility.Visible && Session.ActiveTab == null;
    internal ProjectSnapshots ShellHistory => HistoryStore;
    internal string? ShellShortcut(Key key, ModifierKeys modifiers) => EditorHotkeys.Match(key,modifiers,settings.Hotkeys);

    internal IEnumerable<(ScriptDocument Document,string Title)> ShellDocuments =>
        OpenEditors.Where(e => e.Document != null).Select(e => (e.Document!,
            Path.GetFileName(e.Document!.FilePath)+(e.HasUnsavedChanges ? " *" : "")));

    // Always resolve the actual document again. A close/reopen at the same
    // path invalidates the old tab, including queued automation requests.
    internal async Task ShellDocumentAsync(ScriptDocument document,bool close)
    {
        if (ShellBusy || closed || Session.FindDocument(document.FilePath) is not {} model ||
            model.Document != document || !tabViews.TryGetValue(model,out var tab) ||
            tab.Tag is not ScriptEditor editor) return;
        if (close)
        {
            // WPF can select a neighbour when an item disappears. Closing a
            // background tab from the SDL file list must keep that list active.
            bool files = ShellFiles;
            await CloseEditorTabAsync(editor);
            if (files && !closed && !ShellFiles) ShowFileBrowser();
        }
        else { DocumentTabs.SelectedItem = tab; ShowActiveEditor(); }
    }

    internal async Task ShellCommandAsync(string action,string? path=null)
    {
        if (ShellBusy || closed) return;
        switch (action)
        {
            case "new": await CreateProjectAsync(); break;
            case "file.open": await SelectProjectAsync(); break;
            case "recent" when path != null: await OpenStoredProjectAsync(path); break;
            case "forget" when path != null: await ForgetStoredProjectAsync(path); break;
            case "home": await ReturnHomeAsync(); break;
            case "general.help": await OpenWorkspaceHelpAsync(); break;
            case "navigation.refresh" when currentProject != null:
                await RunOperationAsync(() => OpenProjectAsync(currentProject.Path),"Обновление списка…"); break;
            case "translations": ShowProjectTranslations(); break;
            case "appearance": BtnAppearance_Click(this,new RoutedEventArgs()); break;
            case "project": ProjectParameters_Click(this,new RoutedEventArgs()); break;
            case "scene": SceneParameters_Click(this,new RoutedEventArgs()); break;
            case "import": await ImportFileAsync(); break;
            default: await ExecuteWorkspaceActionAsync(action); break;
        }
    }
}
#endif
