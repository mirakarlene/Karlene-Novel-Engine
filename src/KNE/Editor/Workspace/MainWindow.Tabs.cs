// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Windows;
using System.Windows.Controls;
using KNE.Workspaces;
using EditorTab = KNE.Workspaces.WorkspaceTab<KNE.ScriptDocument>;

namespace KNE;

public partial class MainWindow
{
    private readonly Dictionary<EditorTab, TabItem> tabViews = [];
    private readonly SemaphoreSlim openingEditor = new(1, 1);
    private ScriptEditor ActiveEditor => ActiveView?.Tag as ScriptEditor ?? SceneEditor;
    private TabItem? ActiveView => Session.ActiveTab is { } tab ? tabViews[tab] : null;
    private IEnumerable<ScriptEditor> OpenEditors => Session.Tabs.Where(tab => tab.Kind == TabKind.Document)
        .Select(tab => (ScriptEditor)tabViews[tab].Tag);
    private readonly HashSet<string> expandedTreePaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ScriptEditor, EventHandler> tabStateHandlers = [];
    private string? selectedTreePath;

    private bool IsDocumentOpen(string path) => Session.FindDocument(path) != null;

    private async Task OpenScriptAsync(string path)
    {
        if (currentProject == null) return;
        path = PathSafety.EnsureInside(currentProject.Path, path);
        // The first tab reuses the XAML editor. Reserve it across both reads
        // so simultaneous requests cannot attach two documents to that view.
        var cancellation = Session.ProjectCancellation;
        await openingEditor.WaitAsync(cancellation);
        try
        {
            cancellation.ThrowIfCancellationRequested();
            ScriptEditor? editor = null;
            EditorTab model;
            try
            {
                model = await Session.OpenDocumentAsync(path, async (project, token) =>
                {
                    editor = OpenEditors.Any() ? CreateTabEditor() : SceneEditor;
#if KNE_LIDARA_HOST
                    editor.NativeText=ShellNativeCode;
#endif
                    await editor.OpenWorkspaceDocumentAsync(project.Path, path, token);
                    return editor.Document!;
                });
                cancellation.ThrowIfCancellationRequested();
            }
            catch
            {
                if (editor != null) ReleaseEditor(editor);
                throw;
            }
            if (editor != null) AttachDocument(model, editor, currentProject!.Path, path);
            DocumentTabs.SelectedItem = tabViews[model];
            ShowActiveEditor();
        }
        finally { openingEditor.Release(); }
    }

    private void AttachDocument(EditorTab model, ScriptEditor editor, string projectPath, string path)
    {
        var tab = new TabItem { Tag = editor };
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        var title = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) };
        void UpdateHeader()
        {
            // Lua conversion replaces the document in the same editor.
            if (editor.Document is { } document && document != model.Document)
                Session.ReplaceDocument(model, document);
            string currentPath = model.Document!.FilePath;
            title.Text = Path.GetFileName(currentPath) + (editor.HasUnsavedChanges ? " *" : "");
            tab.ToolTip = Path.GetRelativePath(projectPath, currentPath);
        }
        EventHandler changed = (_, _) => UpdateHeader();
        editor.DocumentStateChanged += changed;
        tabStateHandlers.Add(editor, changed);
        var close = new Button { Content = "×", ToolTip = "Закрыть «" + Path.GetFileName(path) + "»", Padding = new Thickness(5, 0, 5, 0) };
        close.Click += async (_, args) =>
        {
            args.Handled = true;
            await RunOperationAsync(() => CloseEditorTabAsync(editor), "Закрытие вкладки…");
        };
        header.Children.Add(title); header.Children.Add(close); tab.Header = header; UpdateHeader();
        AttachView(model, tab);
    }

    private void AttachView(EditorTab model, TabItem view)
    {
        tabViews.Add(model, view);
        DocumentTabs.Items.Add(view);
    }

    private EditorTab? ModelOf(TabItem? view) => view == null ? null :
        tabViews.FirstOrDefault(pair => pair.Value == view).Key;

    private void RemoveWorkspaceTab(TabItem view)
    {
        if (ModelOf(view) is not { } model) return;
        Session.Close(model);
        tabViews.Remove(model);
        DocumentTabs.Items.Remove(view);
    }

    private ScriptEditor CreateTabEditor()
    {
        var editor = windows.CreateEditor();
        editor.ShowGraphGrid = settings.ShowGraphGrid;
        editor.ExtendedSceneBlockLimit = settings.Editor.ExtendedSceneBlockLimit;
        editor.ApplyBlockGlow(settings.Editor.GlowMode, settings.Editor.SmoothBlockGlow);
        editor.ApplyGraphMinimap(settings.GraphMinimap);
        editor.ApplyChoicePresentation(settings.Editor.NumberChoiceBadges, settings.Editor.ChoiceChevron);
        editor.Saved += EditorSaved;
        editor.BlockLibraryRequested += SceneEditor_BlockLibraryRequested;
        editor.TestSceneRequested += SceneEditor_TestSceneRequested;
        editor.ExternalEditorRequested += SceneEditor_ExternalEditorRequested;
        editor.LuaFileConverted += SceneEditor_LuaFileConverted;
        editor.RunRequested += SceneEditor_RunRequested;
        editor.MainSceneRequested += SceneEditor_MainSceneRequested;
        editor.CloseRequested += SceneEditor_CloseRequested;
        editor.ProjectScriptRequested += SceneEditor_ProjectScriptRequested;
        editor.SubsystemRequested += SceneEditor_SubsystemRequested;
        EditorWorkspace.Children.Add(editor);
        return editor;
    }

    private void DocumentTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source == DocumentTabs) ShowActiveEditor();
    }

    private void ShowActiveEditor()
    {
        if (EditorWorkspace == null) return;
        Session.Select(ModelOf(DocumentTabs.SelectedItem as TabItem));
        var active = ActiveView?.Tag;
#if KNE_LIDARA_HOST
        if (active is ScriptEditor { Document: { Graph: not null } graphDocument })
            lastExtensionGraph = new(graphDocument);
#endif
        bool editing = active != null;
        DocumentTabs.Visibility = DocumentTabs.HasItems ? Visibility.Visible : Visibility.Collapsed;
        foreach (var editor in EditorWorkspace.Children.OfType<ScriptEditor>())
            editor.Visibility = ReferenceEquals(active, editor) ? Visibility.Visible : Visibility.Collapsed;
        foreach (var view in EditorWorkspace.Children.OfType<FrameworkElement>().Where(view => view.Tag is PluginEditorTab or SceneNavigatorTab or RemoteDebugTab))
            view.Visibility = ReferenceEquals(active, view.Tag) ? Visibility.Visible : Visibility.Collapsed;
        EditorWorkspace.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        FileBrowserPanel.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        ApplyBrowserView();
    }

    private async Task CloseEditorTabAsync(ScriptEditor editor)
    {
        var tab = tabViews.Values.FirstOrDefault(item => ReferenceEquals(item.Tag, editor));
        if (tab == null || !await editor.CanLeaveAsync() || ModelOf(tab) == null) return;
        RemoveWorkspaceTab(tab);
        ReleaseEditor(editor);
        ShowActiveEditor();
    }

    private void ReleaseEditor(ScriptEditor editor)
    {
        DetachTabState(editor);
        editor.CloseDetachedProperties();
        editor.Clear();
        if (editor == SceneEditor) return;
        editor.Saved -= EditorSaved;
        editor.BlockLibraryRequested -= SceneEditor_BlockLibraryRequested;
        editor.TestSceneRequested -= SceneEditor_TestSceneRequested;
        editor.ExternalEditorRequested -= SceneEditor_ExternalEditorRequested;
        editor.LuaFileConverted -= SceneEditor_LuaFileConverted;
        editor.RunRequested -= SceneEditor_RunRequested;
        editor.MainSceneRequested -= SceneEditor_MainSceneRequested;
        editor.CloseRequested -= SceneEditor_CloseRequested;
        editor.ProjectScriptRequested -= SceneEditor_ProjectScriptRequested;
        editor.SubsystemRequested -= SceneEditor_SubsystemRequested;
        EditorWorkspace.Children.Remove(editor);
    }

    private async Task<bool> CanLeaveAllAsync()
    {
        foreach (var editor in OpenEditors.ToArray()) if (!await editor.CanLeaveAsync()) return false;
        return true;
    }

    private async Task SaveAllEditorsAsync()
    {
        await Session.CaptureDocuments().SaveAsync(SaveTabAsync);
        QueueProjectBackup();
    }

    private Task SaveTabAsync(EditorTab tab, ScriptDocument document)
    {
        if (!tabViews.TryGetValue(tab, out var view) || view.Tag is not ScriptEditor editor ||
            !ReferenceEquals(document, editor.Document))
            throw new OperationCanceledException("Вкладка сценария уже закрыта или заменена.");
        return editor.SaveAsync();
    }

    private void ClearEditorTabs()
    {
        var editors = OpenEditors.ToArray();
        editorBindings?.CloseTabs();
        DocumentTabs.Items.Clear();
        tabViews.Clear();
        Session.CloseProject();
        foreach (var debug in EditorWorkspace.Children.OfType<RemoteDebugView>().ToArray()) _ = debug.DisposeAsync();
        foreach (var view in EditorWorkspace.Children.OfType<FrameworkElement>().Where(view => view.Tag is PluginEditorTab or SceneNavigatorTab or RemoteDebugTab).ToArray()) EditorWorkspace.Children.Remove(view);
        foreach (var editor in editors) ReleaseEditor(editor);
        if (!editors.Contains(SceneEditor)) SceneEditor.Clear();
        ShowActiveEditor();
    }

    private void DetachTabState(ScriptEditor editor)
    {
        if (tabStateHandlers.Remove(editor, out var handler)) editor.DocumentStateChanged -= handler;
    }

    private static IEnumerable<ProjectTreeNode> FlattenTree(IEnumerable<ProjectTreeNode> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            foreach (var child in FlattenTree(node.Children)) yield return child;
        }
    }

    private void RememberTreeState()
    {
        if (ProjectFilesTree.ItemsSource is not IEnumerable<ProjectTreeNode> roots) return;
        foreach (var node in FlattenTree(roots))
        {
            if (node.IsExpanded) expandedTreePaths.Add(node.RelativePath);
            else expandedTreePaths.Remove(node.RelativePath);
            if (node.IsSelected) selectedTreePath = node.RelativePath;
        }
    }
}
