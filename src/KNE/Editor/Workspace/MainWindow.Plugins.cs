// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Controls;

namespace KNE;

public partial class MainWindow
{
    /// <summary>The project currently open in the editor.</summary>
    public ProjectInfo? Project => ProjectPanel.Visibility == Visibility.Visible ? currentProject : null;
    private PluginHost? editorPlugins;
    private string? pluginProject;
    private EditorPluginBindings? editorBindings;
    private void LoadEditorPlugins(string? projectDirectory)
    {
        Dispatcher.VerifyAccess();
        if (closed || pluginProject == (projectDirectory ?? "")) return;
        UnloadEditorPlugins();
        lastApplicationPluginLoads.Clear();
#if KNE_LIDARA_HOST
        // The experimental workspace owns its v2 session. Never send these
        // sources through v1 or retry them there after a failed admission.
        if (projectDirectory != null && ExtensionProfile?.Matches(projectDirectory) == true)
        {
            RefreshThemeChoices();
            AddTranslationsButton();
            AddSceneNavigatorButton();
            applicationPluginLoadError = null;
            pluginProject = projectDirectory;
            return;
        }
#endif
        if (!EngineLaunch.PluginsEnabled)
        {
            RefreshThemeChoices();
            if (projectDirectory != null) { AddTranslationsButton(); AddSceneNavigatorButton(); }
            return;
        }
        if (projectDirectory == null && !settings.ActiveApplicationPlugins.Any()) { RefreshThemeChoices(); return; }
        string directory = projectDirectory ?? System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(settingsStore.SettingsPath))!;
        System.IO.Directory.CreateDirectory(directory);
        var host = windows.Plugins(directory, this, settings);
        try
        {
            host.LoadUi(lifetime.Token, settings.ActiveApplicationPlugins, includeProjectPlugins: projectDirectory != null);
            if (closed) { host.Dispose(); return; }
            editorPlugins = host; pluginProject = projectDirectory ?? ""; PluginCatalog.Current = host.Api;
            RefreshThemeChoices();
            applicationPluginLoadError = null;
            if (projectDirectory == null) return;
            AddTranslationsButton();
            AddSceneNavigatorButton();
            editorBindings = new(PluginToolbar, DocumentTabs, EditorWorkspace,
                (title, action) => RunOperationAsync(() => { action(); return Task.CompletedTask; }, title),
                PluginEditor, ShowActiveEditor,
                tab => AttachView(Session.OpenTool(Workspaces.TabKind.Plugin), tab), RemoveWorkspaceTab);
            editorBindings.Attach(host.Api.commands, host.Api.tabs);
        }
        catch (Exception error) { UnloadEditorPlugins(); host.Dispose(); applicationPluginLoadError = error.Message; throw; }
        finally
        {
            foreach (var (path, status) in host.ApplicationLoads) lastApplicationPluginLoads[path] = status;
        }
    }
    private long pluginGeneration;

    private PluginEditorContext PluginEditor()
    {
        // A plugin can retain this context past a reload, even at the same
        // project path. Never let a retired generator edit the next session,
        // or keep the window alive through the context's delegates.
        var owner = new WeakReference<MainWindow>(this);
        long generation = pluginGeneration;
        ScriptEditor Resolve()
        {
            if (!owner.TryGetTarget(out var window) || window.closed || generation != window.pluginGeneration)
                throw new ObjectDisposedException(nameof(PluginEditorContext));
            window.Dispatcher.VerifyAccess();
            return window.ActiveEditor;
        }
        return new(currentProject!.Path, () => Resolve().GetPluginGraph(), graph => Resolve().ReplacePluginGraph(graph));
    }
    private Button AddPluginButton(string title, Action execute, double horizontalPadding = 14)
    {
        var button = EditorPluginBindings.CreateButton(title, horizontalPadding);
        button.Click += async (_, _) => await RunOperationAsync(() => { execute(); return Task.CompletedTask; }, title);
        PluginToolbar.Children.Add(button);
        return button;
    }
    private void UnloadEditorPlugins()
    {
        Dispatcher.VerifyAccess();
        // Invalidate contexts before detaching views can re-enter the dispatcher.
        pluginGeneration++;
        editorBindings?.Dispose(); editorBindings = null;
        PluginToolbar.Children.Clear();
        if (ReferenceEquals(PluginCatalog.Current, editorPlugins?.Api)) PluginCatalog.Current = null;
        foreach (var editor in EditorWorkspace.Children.OfType<ScriptEditor>()) editor.ApplyPluginTexture();
        editorPlugins?.Dispose(); editorPlugins = null; pluginProject = null;
    }
}
