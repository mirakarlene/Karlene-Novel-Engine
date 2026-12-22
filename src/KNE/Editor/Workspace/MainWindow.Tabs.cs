// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace KNE;

public partial class MainWindow
{
    private ScriptEditor ActiveEditor => (DocumentTabs?.SelectedItem as TabItem)?.Tag as ScriptEditor ?? SceneEditor;
    private IEnumerable<ScriptEditor> OpenEditors => DocumentTabs.Items.Cast<TabItem>().Select(tab => tab.Tag).OfType<ScriptEditor>();
    private readonly HashSet<string> expandedTreePaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ScriptEditor, EventHandler> tabStateHandlers = [];
    private string? selectedTreePath;

    private bool IsDocumentOpen(string path) => OpenEditors.Any(editor =>
        editor.Document?.FilePath.Equals(path, StringComparison.OrdinalIgnoreCase) == true);

    private async Task OpenScriptAsync(string path)
    {
        if (currentProject == null) return;
        path = PathSafety.EnsureInside(currentProject.Path, path);
        var existing = DocumentTabs.Items.Cast<TabItem>().FirstOrDefault(tab =>
            (tab.Tag as ScriptEditor)?.Document?.FilePath.Equals(path, StringComparison.OrdinalIgnoreCase) == true);
        if (existing != null) { DocumentTabs.SelectedItem = existing; ShowActiveEditor(); return; }

        var editor = OpenEditors.Any() ? CreateTabEditor() : SceneEditor;
        string projectPath = currentProject.Path;
        try { await editor.OpenAsync(projectPath, path); }
        catch { if (editor != SceneEditor) EditorWorkspace.Children.Remove(editor); throw; }
        var tab = new TabItem { Tag = editor, ToolTip = Path.GetRelativePath(currentProject.Path, path) };
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        var title = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) };
        void UpdateHeader()
        {
            string currentPath = editor.Document?.FilePath ?? path;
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
        DocumentTabs.Items.Add(tab); DocumentTabs.SelectedItem = tab;
        ShowActiveEditor();
    }

    private ScriptEditor CreateTabEditor()
    {
        var editor = new ScriptEditor { ShowGraphGrid = settings.ShowGraphGrid, ExtendedSceneBlockLimit = settings.Editor.ExtendedSceneBlockLimit };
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
        var active = (DocumentTabs.SelectedItem as TabItem)?.Tag;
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
        var tab = DocumentTabs.Items.Cast<TabItem>().FirstOrDefault(item => ReferenceEquals(item.Tag, editor));
        if (tab == null || !await editor.CanLeaveAsync()) return;
        DocumentTabs.Items.Remove(tab);
        DetachTabState(editor);
        editor.CloseDetachedProperties();
        editor.Clear();
        if (editor != SceneEditor) EditorWorkspace.Children.Remove(editor);
        ShowActiveEditor();
    }

    private async Task<bool> CanLeaveAllAsync()
    {
        foreach (var editor in OpenEditors.ToArray()) if (!await editor.CanLeaveAsync()) return false;
        return true;
    }

    private async Task SaveAllEditorsAsync()
    {
        foreach (var editor in OpenEditors.ToArray()) await editor.SaveAsync();
        QueueProjectBackup();
    }

    private void ClearEditorTabs()
    {
        var editors = OpenEditors.ToArray();
        editorBindings?.CloseTabs();
        DocumentTabs.Items.Clear();
        foreach (var debug in EditorWorkspace.Children.OfType<RemoteDebugView>().ToArray()) _ = debug.DisposeAsync();
        foreach (var view in EditorWorkspace.Children.OfType<FrameworkElement>().Where(view => view.Tag is PluginEditorTab or SceneNavigatorTab or RemoteDebugTab).ToArray()) EditorWorkspace.Children.Remove(view);
        foreach (var editor in editors)
        {
            DetachTabState(editor);
            editor.CloseDetachedProperties();
            editor.Clear();
            if (editor != SceneEditor) EditorWorkspace.Children.Remove(editor);
        }
        SceneEditor.Clear();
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
