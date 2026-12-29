// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.VisualBasic;
using Microsoft.Win32;

namespace KNE;

public partial class MainWindow : Window
{
    private readonly UserSettingsStore settingsStore;
    private readonly CancellationTokenSource lifetime = new();
    private UserSettings settings = new();
    private Task<UserSettings>? openingSettings;
    private readonly EditorComposition composition;
    internal Workspaces.WorkspaceSession<ProjectInfo, ScriptDocument> Session => composition.Session;
    private ProjectInfo? currentProject => Session.Project;
    private bool busy;
    private bool closed;
    private ProjectChangeMonitor? monitor;
    private string? monitoredPath;
    private bool pendingRefresh;
    internal Task ProjectRefresh { get; private set; } = Task.CompletedTask;
    private int viewRevision;
    private bool closeApproved;
    private bool checkingClose;

    private readonly EditorWindowFactory windows;

    public MainWindow() : this(null, null) { }

    internal MainWindow(Action<Window>? showTestingWindow, Action<string>? openAnalysisReport) : this(showTestingWindow, openAnalysisReport, null, null) { }

    internal MainWindow(Action<Window>? showTestingWindow, Action<string>? openAnalysisReport,
        Func<Window, string, string?>? selectProjectScript, Action<ProcessStartInfo>? openProjectScript,
        EditorWindowFactory? factory = null)
    {
        windows = factory ?? new();
        settingsStore = windows.Settings;
        composition = windows.CreateWorkspace();
        try { InitializeComponent(); }
        catch { composition.Dispose(); throw; }
        ProjectFilesTree.AddHandler(TreeViewItem.CollapsedEvent, new RoutedEventHandler(ProjectFilesTree_Collapsed));
        BehaviorSettingsPage.Content = GeneralSettingsPage.BehaviorPage;
        InitializeAutomation();
        SceneEditor.Saved += EditorSaved;
        SceneEditor.LuaFileConverted += SceneEditor_LuaFileConverted;
        EditorTheme.Apply(this, settings.Theme);
        ThemeInput.ItemsSource = EditorTheme.Themes;
        WelcomeObjectInput.ItemsSource = WelcomeBubbles.Objects;
        AccessibilityCards.ItemsSource = BlockAccessibility.Modes;
        GraphMinimapSizeInput.ItemsSource = GraphMinimapSettings.Sizes;
        GraphMinimapCornerInput.ItemsSource = GraphMinimapSettings.Corners;
        UpdateWelcomeGreeting();
        UpdateDesignPreferences();
        SceneEditor.ProjectScriptRequested += SceneEditor_ProjectScriptRequested;
        SceneEditor.SubsystemRequested += SceneEditor_SubsystemRequested;
        previews = new(DocumentTabs, showTestingWindow ?? (window => { window.Owner = this; window.Show(); }), windows.Previews,
            () => PlayerShellRequest.Resolve(default, ShellOptions.EnvironmentOptions(),
                new(settings.Editor.PlayerShell, settings.Editor.PlayerApi)));
        presentAnalysisReport = openAnalysisReport ?? (path => { using (Process.Start(EditorLauncher.CreateStartInfo(settings.EditorPath, path))) { } });
        chooseProjectScript = selectProjectScript ?? ShowProjectScriptDialog;
        launchProjectScript = openProjectScript ?? (info => { using (Process.Start(info)) { } });
        storageTimer.Tick += async (_, _) => { if (WelcomePanel.Visibility == Visibility.Visible) await RefreshStoredProjectsAsync(); };
    }

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (EngineDiagnostics.Current?.Snapshot.Failure != null) { closeApproved = true; return; }
        if (closeApproved || (!OpenEditors.Any() && !busy && !LibraryView.HasPendingPreferenceSave && !previews.HasWindows)) return;
        e.Cancel = true;
        if (checkingClose || busy) return;
        checkingClose = true;
        try
        {
            if (await CanLeaveAllAsync())
            {
                await LibraryView.FlushPendingPreferencesAsync();
                await previews.CloseAsync();
                closeApproved = true;
                // Closing may complete synchronously; re-enter Close only after this event has returned.
                _ = Dispatcher.BeginInvoke(new Action(Close));
            }
        }
        catch (Exception ex)
        {
            OperationStatus.Text = ex.Message;
            if (IsVisible) KneMessageBox.Show(this, ex.Message, "Ошибка сохранения");
        }
        finally { checkingClose = false; }
    }

    internal void PrepareStartup(Task<UserSettings> preferences)
    {
        openingSettings = preferences;
        StartupLoading.Visibility = Visibility.Visible;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e) => await StartWorkspaceAsync();

    private TaskCompletionSource? initializing;
    internal Task StartWorkspaceAsync()
    {
        // Publish the gate before entering any operation that can pump a
        // nested dispatcher. Showing this WPF window later must not load a
        // second project or register application plugins a second time.
        if (initializing != null) return initializing.Task;
        initializing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = StartOnceAsync(initializing);
        return initializing.Task;
    }

    private async Task StartOnceAsync(TaskCompletionSource ready)
    {
        try
        {
            await LoadWorkspaceAsync();
            ready.SetResult();
        }
        catch (Exception error) { ready.SetException(error); }
    }

    private async Task LoadWorkspaceAsync()
    {
        bool prepared = StartupLoading.Visibility == Visibility.Visible;
        if (prepared)
        {
            StartupLoading.Focus();
            // Allow the themed loading surface to render before the workspace is initialized.
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
        }
        if (closed) return;
        try { await RunOperationAsync(InitializeWorkspaceAsync, "Загрузка настроек…"); }
        finally { StartupLoading.Visibility = Visibility.Collapsed; }
    }

    private async Task InitializeWorkspaceAsync()
    {
        settings = await (openingSettings ?? settingsStore.LoadAsync());
        LoadGeneralSettings(); ApplyEditorPreferences();
        ProjectBrowserViewInput.SelectedValue = settings.ProjectBrowserView;
        GraphGridInput.IsChecked = settings.ShowGraphGrid;
        SceneEditor.ShowGraphGrid = settings.ShowGraphGrid;
        LoadGraphMinimapInputs();
        SceneEditor.ApplyGraphMinimap(settings.GraphMinimap);
        SceneEditor.ApplyChoicePresentation(settings.Editor.NumberChoiceBadges, settings.Editor.ChoiceChevron);
        ApplyBrowserView();
        ApplyProjectTreeNameMode();
        ReloadApplicationPlugins();
        ResetApplicationPluginDraft();
        AppGraphicsInput.Value = settings.Graphics; GraphicsEnvironment.SetSettings(this, settings.Graphics);
        TxtEditorPath.Text = settings.EditorPath;
        TxtProjectsStorage.Text = settings.ProjectsStoragePath;
        TxtUserName.Text = settings.UserName;
        ThemeInput.SelectedValue = EditorTheme.Normalize(settings.Theme);
        EditorTheme.Apply(this, settings.Theme);
        UpdateWelcomeGreeting();
        UpdateDesignPreferences();
        await RefreshStoredProjectsAsync();
        storageTimer.Start();
        lastClockTick = sessionTime.Elapsed; automationTimer.Start();
        await ApplyStartupBehaviorAsync();
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        closed = true;
        try { ClearEditorTabs(); }
        finally { composition.Dispose(); }
        foreach (var playtest in projectPlaytests) playtest.Dispose();
        projectPlaytests.Clear();
        UnloadEditorPlugins();
        storageTimer.Stop();
        automationTimer.Stop(); notificationDelivery.Dispose(); sessionTime.Stop();
        lifetime.Cancel();
        _ = previews.CloseAsync();
        monitor?.Dispose();
    }

    private async Task RunOperationAsync(Func<Task> operation, string status, bool keepSettingsPalette = false)
    {
        if (busy || closed) return;
        busy = true;
        WelcomePanel.IsEnabled = ProjectPanel.IsEnabled = false;
        System.Windows.Input.KeyEventHandler blockSettingsInput = (_, e) => e.Handled = true;
        if (keepSettingsPalette)
        {
            // Disabled templates repaint the entire settings page while disk
            // writes are in flight. Block input without changing its visual state.
            SettingsPanel.IsHitTestVisible = false;
            SettingsPanel.PreviewKeyDown += blockSettingsInput;
        }
        else SettingsPanel.IsEnabled = false;
        keepProjectResult = false;
        OperationStatus.Text = status;
        EngineDiagnostics.Trace("Операция редактора", status);
        try
        {
            await operation();
            if (!closed && OperationStatus.Text == status) OperationStatus.Text = "";
        }
        catch (OperationCanceledException) { if (!closed) OperationStatus.Text = "Операция отменена."; }
        catch (Exception ex)
        {
            if (!closed)
            {
                OperationStatus.Text = "Операция не завершена. " + ex.Message;
                notifications.Add(new("error", ex.Message, Critical: true));
#if KNE_LIDARA_HOST
                if (ShellOperationError != null) await ShellOperationError(ex.Message);
                else
#endif
                if (IsVisible) KneMessageBox.Show(this, ex.Message, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        finally
        {
            busy = false;
            if (keepSettingsPalette) SettingsPanel.PreviewKeyDown -= blockSettingsInput;
            if (!closed)
            {
                WelcomePanel.IsEnabled = ProjectPanel.IsEnabled = true;
                if (keepSettingsPalette) SettingsPanel.IsHitTestVisible = true;
                else SettingsPanel.IsEnabled = true;
            }
            if (pendingRefresh && !closed) { pendingRefresh = false; ProjectRefresh = RefreshChangedProjectAsync(); }
        }
    }

    private void ShowPanel(UIElement panel)
    {
        if (SettingsPanel.Visibility == Visibility.Visible && panel != SettingsPanel)
        {
            ThemeInput.SelectedValue = EditorTheme.Normalize(settings.Theme);
            UpdateDesignPreferences();
        }
        WelcomePanel.Visibility = panel == WelcomePanel ? Visibility.Visible : Visibility.Collapsed;
        ProjectPanel.Visibility = panel == ProjectPanel ? Visibility.Visible : Visibility.Collapsed;
        TutorialsPanel.Visibility = panel == TutorialsPanel ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = panel == SettingsPanel ? Visibility.Visible : Visibility.Collapsed;
#if KNE_LIDARA_HOST
        if (panel == WelcomePanel || panel == ProjectPanel && ShellFiles) FilesRequested?.Invoke();
#endif
    }

    private async Task<bool> OpenProjectAsync(string path, bool remember = false)
    {
        ProjectInfo loaded;
        try { loaded = await ProjectLoader.LoadProjectAsync(path, lifetime.Token); }
        catch (InvalidDataException error) when (ProjectCompatibility.FromError(error) is { } issue)
        {
            _ = await SelectCompatibilityActionAsync([issue]);
            return false;
        }
        loaded.ApplicationPlugins = settings.ActiveApplicationPlugins.ToArray();
        loaded.PluginSandboxMode = settings.PluginSandboxMode;
        loaded.DisabledApplicationPlugins = settings.DisabledApplicationPlugins.ToArray();
        if (closed) return false;
        if (!await CheckCompatibilityAsync(loaded)) return false;
        string? identityWarning = null;
        bool switching = currentProject != null && !Session.IsCurrentProject(loaded);
        if (switching && !await CanLeaveAllAsync()) return false;
        if (!IsDocumentOpen(Path.Combine(loaded.Path, ProjectDiagnosticsTemplate.CodePath)))
        {
            try { await ProjectDiagnosticsTemplate.UpdateStockAsync(loaded, lifetime.Token); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            { identityWarning = " Не удалось обновить заводской gamelogic: " + error.Message; }
        }
        try { await FrameCatalog.SynchronizeAsync(loaded, lifetime.Token); }
        catch (OperationCanceledException) { throw; }
        catch (Exception error) { identityWarning += " Не удалось обновить ID фреймов: " + error.Message; }
        if (closed) return false;
        // Keep the previous workspace intact until preparation has succeeded.
        if (switching)
        {
            ClearEditorTabs();
            expandedTreePaths.Clear(); selectedTreePath = null;
            ProjectFilesTree.ItemsSource = null;
            EditorWorkspace.Visibility = ActiveEditor.Visibility = Visibility.Collapsed;
            FilesDataGrid.Visibility = Visibility.Visible;
        }
        if (!Session.IsCurrentProject(loaded))
        { browserDirectory = ""; FileSearch.Clear(); }
        Session.SetProject(loaded);
        ScheduleProjectAutomation(loaded.Path);
        try { LoadEditorPlugins(loaded.Path); } catch (Exception error) { identityWarning += " Не удалось загрузить расширения: " + error.Message; }
        EngineDiagnostics.Current?.SetProject(loaded.Title, loaded.Path);
        ProjectTitleTextBlock.Text = loaded.Name;
        await UpdateFileViewAsync();
        if (closed) return false;
        WatchProject(loaded.Path);
        // A log created after the filesystem snapshot and before the watcher
        // was installed has no event to replay.
        if (SynchronizeStartupLog(loaded)) await UpdateFileViewAsync();
        if (closed) return false;
        ShowPanel(ProjectPanel);
        FileCountStatus.Text = "Файлов: " + loaded.Files.Count;
        OperationStatus.Text = string.Join(Environment.NewLine, loaded.Warnings.Take(5));
        OperationStatus.Text += identityWarning;
        if (remember)
        {
            settings.RememberProject(loaded.Path);
            await RefreshStoredProjectsAsync();
            try { await settingsStore.SaveAsync(settings); }
            catch (Exception ex) { OperationStatus.Text += " Не удалось сохранить список проектов: " + ex.Message; }
        }
        return true;
    }

    private async void BtnSelectProject_Click(object sender, RoutedEventArgs e) => await SelectProjectAsync();

    private async Task SelectProjectAsync()
    {
        var dialog = new OpenFolderDialog { Title = "Выберите папку с project.json" };
        if (dialog.ShowDialog(this) == true)
            await RunOperationAsync(() => OpenProjectAsync(dialog.FolderName, remember: true), "Открытие проекта…");
    }

    private async void BtnCreateProject_Click(object sender, RoutedEventArgs e) => await CreateProjectAsync();

    private async Task CreateProjectAsync()
    {
        if (PromptName("Создание проекта", "Введите имя нового проекта:", "") is not { } name) return;
        if (ChooseProjectSetup(this, settings.Theme) is not { } setup) return;
        await CreateWorkspaceProjectAsync(name, setup.Mode, setup.Options);
    }

    internal Task CreateWorkspaceProjectAsync(string name, ProjectAuthoringMode mode, ProjectCreationOptions options) =>
        CreateFromDraftAsync(name,mode,options,null,null);

    internal Task CreateFromDraftAsync(string name,ProjectAuthoringMode mode,ProjectCreationOptions options,
        Func<Task<(string Parent,string Name)?>>? chooseStorage,Action<Exception>? failed) =>
        RunOperationAsync(async () =>
        {
            string path;
            try
            {
                if (!await EnsureProjectStorageAsync(chooseStorage)) return;
                path=await ProjectCreator.CreateEmptyProjectAsync(name,settings.ProjectsStoragePath,mode,options,lifetime.Token);
            }
            catch(Exception error) when (failed!=null && error is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
            {
                failed(error);
                return;
            }
            // The folder has been committed. A later opening failure belongs
            // to the workspace and must never offer to create it a second time.
            if (!await OpenProjectAsync(path, remember: true)) return;
            if (currentProject != null) await OpenScriptAsync(currentProject.MainScenePath);
        }, "Создание проекта…");

    internal static (ProjectAuthoringMode Mode, ProjectCreationOptions Options)? ChooseProjectSetup(Window owner, string theme)
    {
        var mode = ProjectAuthoringMode.Code;
        var license = ProjectLicense.None;
        string copyrightHolder = "";
        ProjectSetupDialog.Draft? draft = null;
        while (true)
        {
            var authoring = new ProjectCreationDialog(mode) { Owner = owner };
            EditorTheme.Apply(authoring, theme);
            if (authoring.ShowDialog() != true) return null;
            mode = authoring.AuthoringMode;
            while (true)
            {
                var templates = new ProjectTemplateDialog(theme, mode, license, copyrightHolder) { Owner = owner };
                bool confirmed = templates.ShowDialog() == true;
                license = templates.License;
                copyrightHolder = templates.CopyrightHolder;
                if (!confirmed)
                {
                    if (templates.BackRequested) break;
                    return null;
                }
                var setup = new ProjectSetupDialog { Owner = owner };
                EditorTheme.Apply(setup, theme);
                if (draft != null) setup.RestoreDraft(draft);
                if (setup.ShowSettings() == true)
                    return (mode, setup.Options with { License = license, CopyrightHolder = copyrightHolder });
                if (!setup.BackRequested) return null;
                draft = setup.ReadDraft();
            }
        }
    }

    private async void BtnBack_Click(object sender, RoutedEventArgs e) => await ReturnHomeAsync();

    private async Task ReturnHomeAsync()
    {
        ShowPanel(WelcomePanel);
        ReloadApplicationPlugins();
        await RunOperationAsync(RefreshStoredProjectsAsync, "Обновление списка проектов…");
    }

    private void BtnSettings_Click(object sender, RoutedEventArgs e)
    {
        LoadGeneralSettings();
        ProjectBrowserViewInput.SelectedValue = settings.ProjectBrowserView;
        ProjectTreeNamesInput.SelectedIndex = settings.ScrollLongProjectTreeNames ? 1 : 0;
        GraphGridInput.IsChecked = settings.ShowGraphGrid;
        LoadGraphMinimapInputs();
        SetSettingsPage(0);
        ResetApplicationPluginDraft();
        AppGraphicsInput.Value = settings.Graphics; GraphicsEnvironment.SetSettings(this, settings.Graphics);
        TxtEditorPath.Text = settings.EditorPath;
        TxtProjectsStorage.Text = settings.ProjectsStoragePath;
        TxtUserName.Text = settings.UserName;
        ThemeInput.SelectedValue = EditorTheme.Normalize(settings.Theme);
        UpdateDesignPreferences();
        ShowPanel(SettingsPanel);
    }

    private async Task SaveSettingsAsync()
    {
        string editorPath = TxtEditorPath.Text, storage = TxtProjectsStorage.Text, userName = TxtUserName.Text;
        bool pluginsChanged = HasPluginDraftChanges;
        var editor = GeneralSettingsPage.Value with { LuaLibraryMotion = DisableLuaLibraryMotionInput.IsChecked != true };
        var next = new UserSettings { ProjectBrowserView = ProjectBrowserViewInput.SelectedValue as string == "table" ? "table" : "tiles", ApplicationPlugins = applicationPluginDraft.ToList(), Graphics = AppGraphicsInput.Value, EditorPath = editorPath, ProjectsStoragePath = storage, RecentProjects = settings.RecentProjects, HiddenProjects = settings.HiddenProjects, ProjectLastOpened = settings.ProjectLastOpened, Theme = EditorTheme.Normalize((string?)ThemeInput.SelectedValue), UserName = userName, AccessibilityMode = BlockAccessibility.GetMode(this), WelcomeObjects = WelcomeBubbles.Normalize((string?)WelcomeObjectInput.SelectedValue) };
        next.DisabledApplicationPlugins = applicationPluginDraft.Where(disabledApplicationPluginDraft.Contains).ToList();
        next.PluginSandboxMode = SelectedPluginSandbox;
        next.Editor = editor; next.Hotkeys = EditorHotkeys.Validate(GeneralSettingsPage.Hotkeys);
        next.ScrollLongProjectTreeNames = ProjectTreeNamesInput.SelectedIndex == 1;
        next.ShowGraphGrid = GraphGridInput.IsChecked == true;
        next.GraphMinimap = new(GraphMinimapColorsInput.IsChecked == true,
            GraphMinimapSizeInput.SelectedValue is double width ? width : 126,
            (string?)GraphMinimapCornerInput.SelectedValue ?? "bottom_right");
        await CommitProfileAsync(next,pluginsChanged);
    }

    // Both owners submit an independent candidate. Save first so a failed
    // write never promotes the draft to the running editor's profile.
    private async Task CommitProfileAsync(UserSettings next,bool pluginsChanged,Func<Task<bool>>? confirmReload=null)
    {
        string editorPath = next.EditorPath.Trim().Trim('"');
        if (editorPath.Length > 0 && (!Path.IsPathFullyQualified(editorPath) ||
            !File.Exists(editorPath) || !Path.GetExtension(editorPath).Equals(".exe", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Укажите полный путь к существующему .exe редактора или оставьте поле пустым.");
        string storage = next.ProjectsStoragePath.Trim().Trim('"');
        if (storage.Length > 0)
        {
            if (!Path.IsPathFullyQualified(storage)) throw new ArgumentException("Укажите полный путь хранилища проектов.");
            storage = PathSafety.NormalizeDirectory(storage); PathSafety.RejectLinks(storage);
            Directory.CreateDirectory(storage);
        }
        string userName = next.UserName.Trim();
        if (userName.Length > 80 || userName.Any(char.IsControl)) throw new ArgumentException("Имя пользователя: до 80 символов, без переносов строк и управляющих символов.");
        next.EditorPath = editorPath;
        next.ProjectsStoragePath = storage;
        next.UserName = userName;
        next.Editor.Validate();
        ValidateBackupStorage(next.Editor,storage);
        if (pluginsChanged && !await ConfirmApplicationPluginReloadAsync(confirmReload)) return;
        if (closed) return;
        await settingsStore.SaveAsync(next);
        settings = next; GraphicsEnvironment.SetSettings(this, settings.Graphics);
        ApplyEditorPreferences();
        ApplyBrowserView();
        ApplyProjectTreeNameMode();
        SceneEditor.ApplyGraphMinimap(settings.GraphMinimap);
        SceneEditor.ApplyChoicePresentation(settings.Editor.NumberChoiceBadges, settings.Editor.ChoiceChevron);
        foreach (var scriptEditor in EditorWorkspace.Children.OfType<ScriptEditor>())
        {
            scriptEditor.ShowGraphGrid = settings.ShowGraphGrid;
            scriptEditor.ApplyGraphMinimap(settings.GraphMinimap);
            scriptEditor.ApplyChoicePresentation(settings.Editor.NumberChoiceBadges, settings.Editor.ChoiceChevron);
        }
        if (pluginsChanged) ReloadApplicationPlugins();
        UpdateWelcomeGreeting();
        await RefreshStoredProjectsAsync();
        OperationStatus.Text = applicationPluginLoadError == null ? "Настройки сохранены." : "Настройки сохранены. Не удалось загрузить плагины: " + applicationPluginLoadError;
    }

    private void LoadGraphMinimapInputs()
    {
        var minimap = GraphMinimapSettings.Normalize(settings.GraphMinimap);
        GraphMinimapColorsInput.IsChecked = minimap.ColorCategories;
        GraphMinimapSizeInput.SelectedValue = minimap.Width;
        GraphMinimapCornerInput.SelectedValue = minimap.Corner;
    }

    private async void BtnSaveSettings_Click(object sender, RoutedEventArgs e) =>
        await RunOperationAsync(SaveSettingsAsync, "Сохранение настроек…", keepSettingsPalette: settingsPage == 3);

    private void BtnSettingsBack_Click(object sender, RoutedEventArgs e)
    {
        if (!busy && !closed) ShowPanel(WelcomePanel);
    }

    private void BtnSelectEditor_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Программы (*.exe)|*.exe", Title = "Выберите текстовый редактор" };
        if (dialog.ShowDialog(this) == true) TxtEditorPath.Text = dialog.FileName;
    }

    private async void OpenRecentProject_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path }) await OpenStoredProjectAsync(path);
    }

    private async Task OpenStoredProjectAsync(string path)
    {
        if (!ProjectStorage.IsAvailable(settings, path))
        {
            await RefreshStoredProjectsAsync();
            const string message = "Проект не был обнаружен. Возможно, он перемещён или удалён. Проверьте путь «Хранилище проектов» в настройках.";
            if (MissingProjectWarning != null) MissingProjectWarning(message);
            else KneMessageBox.Show(this, message, "Проект не найден", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        await RunOperationAsync(() => OpenProjectAsync(path, remember: true), "Открытие проекта…");
    }

    private async void FileSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        try { await UpdateFileViewAsync(); }
        catch (Exception ex) { if (!closed) OperationStatus.Text = "Ошибка поиска: " + ex.Message; }
    }

    private async Task UpdateFileViewAsync()
    {
        if (currentProject is not { } project || closed) return;
        int revision = ++viewRevision;
        string query = FileSearch.Text.Trim().Replace('/', Path.DirectorySeparatorChar);
        var files = project.Files.ToArray();
        var tree = await Task.Run(() => ProjectTree.Build(project.Path, files, query, project.Directories), lifetime.Token);
        if (revision != viewRevision || closed || currentProject != project) return;
        RememberTreeState();
        foreach (var node in FlattenTree(tree))
        {
            node.IsExpanded = expandedTreePaths.Contains(node.RelativePath);
            node.IsSelected = node.RelativePath.Equals(selectedTreePath, StringComparison.OrdinalIgnoreCase);
        }
        updatingBrowserTree = true;
        try { browserTree = tree; ProjectFilesTree.ItemsSource = tree; }
        finally { updatingBrowserTree = false; }
        RefreshBrowserEntries();
    }

    private void ProjectFilesTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        // Expanded descendants may restore selection on a later layout pass, after ItemsSource was assigned.
        // Restoring the same path is not a user request to leave the active editor.
        if (updatingBrowserTree || e.NewValue is not ProjectTreeNode node || node.RelativePath.Equals(selectedTreePath, StringComparison.OrdinalIgnoreCase)) return;
        TryNavigateBrowserDirectory(node.File == null ? node.RelativePath : Path.GetDirectoryName(node.RelativePath) ?? "", node.RelativePath, node.File == null);
    }

    private void ProjectFilesTree_Collapsed(object sender, RoutedEventArgs args)
    {
        if (!settings.ScrollLongProjectTreeNames) return;
        // Let WPF finish moving selection out of the collapsed subtree before
        // returning the horizontal viewport to the folder indentation.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (!closed) FindTreeScrollViewer(ProjectFilesTree)?.ScrollToLeftEnd();
        }));
    }

    private void ApplyProjectTreeNameMode()
    {
        ProjectTreeNamesInput.SelectedIndex = settings.ScrollLongProjectTreeNames ? 1 : 0;
        var visibility = settings.ScrollLongProjectTreeNames ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        if (ScrollViewer.GetHorizontalScrollBarVisibility(ProjectFilesTree) == visibility) return;
        ScrollViewer.SetHorizontalScrollBarVisibility(ProjectFilesTree, visibility);
        UpdateProjectTreeLabelWidths(ProjectFilesTree);
    }

    private void ProjectFilesTree_ScrollChanged(object sender, ScrollChangedEventArgs args)
    {
        if (!settings.ScrollLongProjectTreeNames && (args.ViewportWidthChange != 0 || args.HorizontalChange != 0))
            UpdateProjectTreeLabelWidths(ProjectFilesTree);
    }

    private void ProjectTreeLabel_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (!settings.ScrollLongProjectTreeNames && sender is TextBlock label)
            FitProjectTreeLabel(label);
    }

    private void UpdateProjectTreeLabelWidths(DependencyObject parent)
    {
        if (parent is TextBlock { DataContext: ProjectTreeNode } label)
        {
            if (settings.ScrollLongProjectTreeNames) label.ClearValue(FrameworkElement.MaxWidthProperty);
            else FitProjectTreeLabel(label);
            return;
        }
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            UpdateProjectTreeLabelWidths(VisualTreeHelper.GetChild(parent, i));
    }

    private static void FitProjectTreeLabel(TextBlock label)
    {
        // The native TreeViewItem header can measure to its full text width even with scrolling disabled.
        // Use the space remaining after its actual indentation instead.
        for (DependencyObject? parent = VisualTreeHelper.GetParent(label); parent != null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is not ScrollContentPresenter viewport) continue;
            if (viewport.ActualWidth > 0)
                label.MaxWidth = Math.Max(0, viewport.ActualWidth - label.TranslatePoint(new Point(), viewport).X);
            return;
        }
    }

    private static ScrollViewer? FindTreeScrollViewer(DependencyObject parent)
    {
        if (parent is ScrollViewer scroll) return scroll;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (FindTreeScrollViewer(VisualTreeHelper.GetChild(parent, i)) is { } nested) return nested;
        return null;
    }

    private void WatchProject(string path)
    {
        if (monitoredPath == path) { monitor?.SetSaveDirectory(PerformanceSettingsStore.LoadProject(path).ResolveSavesPath(path)); return; }
        pendingRefresh = false;
        monitor?.Dispose();
        monitor = new ProjectChangeMonitor(path);
        monitoredPath = path;
        monitor.StartupLogChanged += (_, _) => Dispatcher.BeginInvoke(new Action(() => _ = RefreshStartupLogAsync(path)));
        var source = monitor;
        monitor.Changed += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
        {
            // A delayed notification from the old snapshot must not reload
            // the restored project after the new watcher has taken over.
            if (!closed && monitor == source && currentProject?.Path == path)
            {
                if (busy) pendingRefresh = true;
                else ProjectRefresh = RefreshChangedProjectAsync();
            }
        }));
    }

    private async Task RefreshStartupLogAsync(string root)
    {
        if (closed || currentProject is not { } project || !project.Path.Equals(root, StringComparison.OrdinalIgnoreCase)) return;
        if (!SynchronizeStartupLog(project)) return;
        try { await UpdateFileViewAsync(); }
        catch (OperationCanceledException) when (closed) { return; }
        if (!closed && currentProject == project) FileCountStatus.Text = "Файлов: " + project.Files.Count;
    }

    private static bool SynchronizeStartupLog(ProjectInfo project)
    {
        string path = Path.Combine(project.Path, RuntimeStartupLog.FileName);
        bool exists;
        try { exists = File.Exists(PathSafety.ResolveRelative(project.Path, RuntimeStartupLog.FileName)); }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException) { exists = false; }
        var existing = project.Files.FirstOrDefault(file => file.FilePath.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (exists == (existing != null)) return false;
        if (exists) project.Files.Add(new ProjectFile { FilePath = path });
        else project.Files.Remove(existing!);
        return true;
    }

    private async Task RefreshChangedProjectAsync()
    {
        if (busy || closed || currentProject is not { } project) return;
#if KNE_LIDARA_HOST
        // A delayed watcher notification from the last project must not
        // replace the welcome page behind the creation wizard. Reopening
        // that project explicitly will read a fresh snapshot from disk.
        if (ShellCompatibility!=null && ShellHome) return;
#endif
        busy = true;
        WelcomePanel.IsEnabled = ProjectPanel.IsEnabled = SettingsPanel.IsEnabled = false;
        // Reports and saves trigger the watcher too. Do not erase the result
        // of a completed command when the reload itself has nothing to report.
        string result = keepProjectResult ? OperationStatus.Text : "";
        try
        {
            if (await OpenProjectAsync(project.Path) && !closed && OperationStatus.Text.Length == 0)
                OperationStatus.Text = result;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!closed) OperationStatus.Text = "Не удалось обновить проект: " + ex.Message; }
        finally
        {
            busy = false;
            if (!closed) WelcomePanel.IsEnabled = ProjectPanel.IsEnabled = SettingsPanel.IsEnabled = true;
            if (pendingRefresh && !closed) { pendingRefresh = false; ProjectRefresh = RefreshChangedProjectAsync(); }
        }
    }

    private async void BtnRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (currentProject is { } project)
            await RunOperationAsync(() => OpenProjectAsync(project.Path), "Обновление списка…");
    }

    private async void FileActionsComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { SelectedItem: ComboBoxItem { Content: string action }, DataContext: ProjectBrowserEntry entry } combo) return;
        // Reset before awaiting or changing ItemsSource: virtualized rows may be recycled.
        combo.SelectedItem = null;
        await PerformBrowserActionAsync(entry, action);
    }

    private Task PerformFileActionAsync(ProjectFile file, string action) => ExecuteFileActionAsync(file, action);

    // Both views use the same guards, prompts and refresh. The replay can
    // supply a dialog result on a disposable project. Null means cancelled.
    private async Task<string?> ExecuteFileActionAsync(ProjectFile file, string action, Func<BrowserDialogResult?>? prompt = null)
    {
        if (busy || currentProject is not { } project) return null;
        string? target = null;
        var operations = new ProjectFiles(project);
        await RunOperationAsync(async () =>
        {
            string source = operations.ValidateSource(file);
            switch (action)
            {
                case "Редактировать":
                    if (ScriptDocument.IsCodePath(source) || ScriptDocument.IsGraphPath(source))
                    {
                        await OpenScriptAsync(source);
                        break;
                    }
                    launchProjectScript(EditorLauncher.CreateStartInfo(settings.EditorPath, source));
                    break;
                case "Переименовать":
                    if (IsDocumentOpen(source))
                        throw new InvalidOperationException("Открытый сценарий нельзя переименовать. Сначала закройте его в редакторе.");
                    string? name = prompt != null ? prompt()?.Value : Interaction.InputBox("Введите новое имя с расширением:", "Переименование", file.FileName);
                    if (string.IsNullOrEmpty(name) || currentProject != project) return;
                    target = await Task.Run(() => operations.Rename(file, name), lifetime.Token);
                    await OpenProjectAsync(project.Path);
                    break;
                case "Дублировать":
                    var copyDialog = CreateFileDialog(project.Path, Path.GetFileNameWithoutExtension(file.FileName) + "_copy" + Path.GetExtension(file.FileName));
                    copyDialog.Title = "Дублировать файл";
                    string? copyPath = prompt != null ? prompt()?.Value : copyDialog.ShowDialog(this) == true ? copyDialog.FileName : null;
                    if (string.IsNullOrEmpty(copyPath) || currentProject != project) return;
                    target = await Task.Run(() => operations.Duplicate(file, copyPath), lifetime.Token);
                    await OpenProjectAsync(project.Path);
                    break;
                case "Переместить":
                    if (IsDocumentOpen(source))
                        throw new InvalidOperationException("Открытый сценарий нельзя переместить. Сначала закройте его в редакторе.");
                    var moveDialog = CreateFileDialog(project.Path, file.FileName);
                    moveDialog.Title = "Переместить файл · выберите новый путь внутри проекта";
                    string? movePath = prompt != null ? prompt()?.Value : moveDialog.ShowDialog(this) == true ? moveDialog.FileName : null;
                    if (string.IsNullOrEmpty(movePath) || currentProject != project) return;
                    target = await Task.Run(() => operations.Move(file, movePath), lifetime.Token);
                    await OpenProjectAsync(project.Path);
                    break;
                case "Удалить":
                    if (IsDocumentOpen(source))
                        throw new InvalidOperationException("Открытый сценарий нельзя удалить. Сначала закройте его в редакторе.");
                    bool confirmed = prompt != null ? prompt() != null : KneMessageBox.Show(this, $"Удалить {file.FileName}? Действие необратимо.", "Удаление",
                        MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
                    if (!confirmed || currentProject != project) return;
                    await Task.Run(() => operations.Delete(file), lifetime.Token);
                    await OpenProjectAsync(project.Path);
                    break;
            }
        }, "Работа с файлом…");
        return target;
    }

    private static SaveFileDialog CreateFileDialog(string root, string suggestedName) => new()
    {
        Title = "Создать новый файл",
        InitialDirectory = root,
        FileName = suggestedName,
        Filter = "Все файлы (*.*)|*.*|KRL (*.krl)|*.krl|Lua (*.lua)|*.lua|Текст (*.txt)|*.txt|JSON (*.json)|*.json",
        AddExtension = true,
        DefaultExt = Path.GetExtension(suggestedName),
        OverwritePrompt = false
    };

    private async void BtnRunProject_Click(object sender, RoutedEventArgs e) => await RunProjectAsync();

    private Task RunProjectAsync() =>
        RunProjectOperationAsync("Запуск проекта…", async (project, token) =>
        {
            await SaveAllEditorsAsync();
            token.ThrowIfCancellationRequested();
            // Re-read configuration and files changed by the external editor.
            if (!await OpenProjectAsync(project.Path)) return;
            if (closed || currentProject == null) return;
            _ = currentProject.MainScenePath;
            _ = currentProject.InitScriptPath;
            token.ThrowIfCancellationRequested();
            await RunConfiguredProjectAsync(currentProject, token);
        });

    private async void BtnOpenScript_Click(object sender, RoutedEventArgs e)
    {
        if (currentProject is not { } project || (FilesDataGrid.SelectedItem as ProjectBrowserEntry)?.File is not { } file) return;
        await RunOperationAsync(() => OpenScriptAsync(new ProjectFiles(project).ValidateSource(file)), "Открытие сценария…");
    }

    private async void BtnAppearance_Click(object sender, RoutedEventArgs e)
    {
        if (currentProject == null) return;
        await RunOperationAsync(async () =>
        {
            var editor = new AppearanceEditor();
            await editor.OpenAsync(currentProject);
            var window = new Window { Title = "Оформление · " + currentProject.Title, Content = editor, Owner = this,
                Width = 1280, Height = 850, MinWidth = 1000, MinHeight = 650, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            EditorTheme.Apply(window, settings.Theme);
            bool approved = false; bool checking = false;
            window.Closing += async (_, args) =>
            {
                if (approved || !editor.IsDirty) return;
                args.Cancel = true;
                if (checking) return;
                checking = true;
                try { if (await editor.CanLeaveAsync()) { approved = true; _ = window.Dispatcher.BeginInvoke(new Action(window.Close)); } }
                catch (Exception ex) { KneMessageBox.Show(window, ex.Message, "Оформление"); }
                finally { checking = false; }
            };
            window.ShowDialog();
            await OpenProjectAsync(currentProject.Path);
        }, "Оформление…");
    }

    private async void OpenScript_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (BrowserItemAtDoubleClick(sender, e.OriginalSource as DependencyObject) is ProjectBrowserEntry entry)
        { e.Handled = true; await OpenBrowserEntryAsync(entry); return; }
        if (currentProject is not { } project || FileAtDoubleClick(sender, e.OriginalSource as DependencyObject) is not { } file ||
            !(ScriptDocument.IsCodePath(file.FilePath) || ScriptDocument.IsGraphPath(file.FilePath))) return;
        e.Handled = true;
        await RunOperationAsync(() => OpenScriptAsync(new ProjectFiles(project).ValidateSource(file)), "Открытие сценария…");
    }

    private void BtnFileList_Click(object sender, RoutedEventArgs e)
    {
        ShowFileBrowser();
    }

    private void SceneEditor_RunRequested(object? sender, EventArgs e) => OpenTestingWindow(sceneTest: false);
    private void SceneEditor_TestSceneRequested(object? sender, EventArgs e) => OpenTestingWindow(sceneTest: true);

    private async void SceneEditor_ExternalEditorRequested(object? sender, EventArgs e)
    {
        if (sender is ScriptEditor { SelectedRawLua: true } raw)
        {
            await RunOperationAsync(() => raw.EditRawLuaAsync(settings.EditorPath), "Открытие исходного кода…");
            return;
        }
        if (ActiveEditor.Document is not { IsVisual: false } document) return;
        await RunOperationAsync(async () =>
        {
            await ActiveEditor.SaveAsync();
            using (Process.Start(EditorLauncher.CreateStartInfo(settings.EditorPath, document.FilePath))) { }
        }, "Открытие внешнего редактора…");
    }

    private async void SceneEditor_LuaFileConverted(object? sender, EventArgs e)
    {
        if (currentProject is { } project)
            await RunOperationAsync(() => OpenProjectAsync(project.Path), "Обновление списка файлов…");
    }

    private async void SceneEditor_MainSceneRequested(object? sender, EventArgs e)
    {
        if (currentProject is not { } project || ActiveEditor.Document is not { } document) return;
        await RunOperationAsync(async () =>
        {
            await ActiveEditor.SaveAsync();
            var program = GameScripts.Load(project);
            string relative = Path.GetRelativePath(project.Path, document.FilePath).Replace('\\', '/');
            if (!program.Main.Path.Equals(relative, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Игра всегда начинается с единственной main(). Назовите функцию выбранного сценария main, а прежнюю main переименуйте, затем повторите действие.");
            string path = PathSafety.ResolveRelative(project.Path, "project.json");
            string original = await File.ReadAllTextAsync(path, lifetime.Token);
            var configuration = JsonSerializer.Deserialize<ProjectConfiguration>(original, ProjectConfiguration.JsonOptions)
                ?? throw new InvalidDataException("Пустая конфигурация проекта.");
            configuration.EntryPoints ??= new EntryPoints();
            configuration.EntryPoints.MainScene = Path.GetRelativePath(project.Path, PathSafety.EnsureInside(project.Path, document.FilePath)).Replace('\\', '/');
            string staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllTextAsync(staging, JsonSerializer.Serialize(configuration, ProjectConfiguration.JsonOptions), lifetime.Token);
                PathSafety.EnsureInside(project.Path, path);
                if (await File.ReadAllTextAsync(path, lifetime.Token) != original) throw new IOException("project.json изменён другим приложением. Повторите действие.");
                File.Move(staging, path, overwrite: true);
            }
            finally { if (File.Exists(staging)) File.Delete(staging); }
            await OpenProjectAsync(project.Path);
            OperationStatus.Text = "Главная сцена: " + configuration.EntryPoints.MainScene;
        }, "Смена главной сцены…");
    }

    private async void SceneEditor_CloseRequested(object? sender, EventArgs e) => await RunOperationAsync(
        () => CloseEditorTabAsync(sender as ScriptEditor ?? ActiveEditor), "Закрытие сценария…");
}
