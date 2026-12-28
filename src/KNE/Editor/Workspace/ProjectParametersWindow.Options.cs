// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace KNE;

public sealed partial class ProjectParametersWindow
{
    internal ProjectMetadataEditor MetadataInput { get; }
    internal ComboBox ResolutionInput { get; } = GraphicsSettingsEditor.Choice(ProjectCreationOptions.Resolutions.Select(r => new GraphicsOption<string>(r.Id, r.Title)).Append(new("custom", "Своё разрешение…")).ToArray());
    internal TextBox CustomWidthInput { get; } = new() { Width = 50, MaxLength = 5 };
    internal TextBox CustomHeightInput { get; } = new() { Width = 50, MaxLength = 5 };
    internal ComboBox PaletteInput { get; } = GraphicsSettingsEditor.Choice(EditorTheme.BuiltInThemes.Select(r => new GraphicsOption<string>(r.Id, r.Label)).Concat([new("violet", "Фиолетовая (прежняя)"), new("custom", "Своя (сохранить цвета)")]).ToArray());
    internal ComboBox PreloadInput { get; } = GraphicsSettingsEditor.Choice([new GraphicsOption<int>(1, "1"), new(2, "2"), new(3, "3")]);
    internal TextBox RollbackInput { get; } = new();
    internal ComboBox AutosaveInput { get; } = GraphicsSettingsEditor.Choice([new GraphicsOption<string>("dialogue", "После каждой реплики"), new("choice", "После каждого выбора"), new("actions", "Каждые N действий")]);
    internal TextBox AutosaveActionsInput { get; } = new();
    internal TextBox MenuMusicInput { get; } = new();
    internal ComboBox PersistentLocationInput { get; } = GraphicsSettingsEditor.Choice(
        [new GraphicsOption<string>("local", "Папка игры (saves)"), new("appdata", "AppData")]);
    internal ComboBox UnavailableSavesInput { get; } = GraphicsSettingsEditor.Choice(
        [new GraphicsOption<string>("read_only", "Продолжить без записи"), new("appdata", "Использовать LocalAppData")]);
    internal ComboBox ConsoleModeInput { get; } = GraphicsSettingsEditor.Choice(
        [new GraphicsOption<string>("embedded", "Встроенная панель"), new("window", "Отдельное окно KNE"), new("terminal", "Системная консоль Windows")]);
    internal TextBox ConsoleHotkeyInput { get; } = new() { MaxLength = 60, ToolTip = "F3 или сочетание, например Ctrl+Shift+D" };
    internal ComboBox FileSystemInput { get; } = GraphicsSettingsEditor.Choice([new GraphicsOption<string>("project", "Только папка проекта"), new("full", "Полный доступ")]);
    private readonly ProjectParameterSession session;
    private void InitializeOptions(ProjectInfo project)
    {
        var resolution = ProjectCreationOptions.Resolutions.FirstOrDefault(r => r.Width == project.Engine.Window.Width && r.Height == project.Engine.Window.Height);
        ResolutionInput.SelectedValue = resolution?.Id ?? "custom"; CustomWidthInput.Text = project.Engine.Window.Width.ToString(); CustomHeightInput.Text = project.Engine.Window.Height.ToString(); PaletteInput.SelectedValue = project.Engine.Theme.Palette;
        PreloadInput.SelectedValue = project.Engine.Performance.PreloadScenes; RollbackInput.Text = project.Engine.Game.RollbackDepth.ToString();
        AutosaveInput.SelectedValue = project.Engine.Game.AutoSaveInterval; AutosaveActionsInput.Text = project.Engine.Game.AutoSaveActions.ToString(); MenuMusicInput.Text = project.Engine.Game.MenuMusic ?? "";
        storyStartInput.Value = project.Engine.Game.StoryStartTransition;
        mainMenuReturnInput.Value = project.Engine.Game.MainMenuReturnTransition;
        RightMousePriorityInput.SelectedValue = project.Engine.Game.RightMousePriority;
        PersistentLocationInput.SelectedValue = project.Engine.Performance.PersistentLocation == "appdata" ? "appdata" : "local";
        UnavailableSavesInput.SelectedValue = project.Engine.Performance.UnavailableSaves;
        ConsoleModeInput.SelectedValue = project.Engine.Performance.ConsoleMode;
        ConsoleHotkeyInput.Text = project.Engine.Performance.ConsoleHotkey;
        AutosaveInput.SelectionChanged += (_, _) => AutosaveActionsInput.IsEnabled = (string?)AutosaveInput.SelectedValue == "actions";
        AutosaveActionsInput.IsEnabled = project.Engine.Game.AutoSaveInterval == "actions";
    }
    private StackPanel ResolutionFields()
    {
        var panel = new StackPanel();
        var row = new Grid { Margin = new(0, 2, 0, 2) };
        row.ColumnDefinitions.Add(new() { Width = new GridLength(0.43, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new() { Width = new GridLength(0.57, GridUnitType.Star) });
        var label = new TextBlock { Text = "Разрешение окна", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(ResolutionInput, label.Text);
        ResolutionInput.Margin = new(0);
        Grid.SetColumn(ResolutionInput, 1);
        row.Children.Add(label);
        row.Children.Add(ResolutionInput);
        panel.Children.Add(row);
        var custom = new WrapPanel { Margin = new(0, 5, 0, 5) };
        custom.Children.Add(new TextBlock { Text = "Ширина", VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 5, 0) }); custom.Children.Add(CustomWidthInput);
        custom.Children.Add(new TextBlock { Text = "Высота", VerticalAlignment = VerticalAlignment.Center, Margin = new(10, 0, 5, 0) }); custom.Children.Add(CustomHeightInput); panel.Children.Add(custom);
        void Refresh() => custom.Visibility = (string?)ResolutionInput.SelectedValue == "custom" ? Visibility.Visible : Visibility.Collapsed;
        ResolutionInput.SelectionChanged += (_, _) => Refresh(); Refresh(); return panel;
    }
    private DockPanel MusicRow()
    {
        var row = new DockPanel(); var browse = new Button { Content = "Выбрать…", Margin = new(8, 0, 0, 0), Padding = new(10, 5, 10, 5) }; DockPanel.SetDock(browse, Dock.Right); row.Children.Add(browse); row.Children.Add(MenuMusicInput);
        browse.Click += (_, _) => { var dialog = new OpenFileDialog { Filter = SceneResourceFilters.Music, InitialDirectory = project.Path }; if (dialog.ShowDialog(this) == true) MenuMusicInput.Text = Path.GetRelativePath(project.Path, dialog.FileName).Replace('\\', '/'); };
        return row;
    }
    private Border SecurityCard(ProjectSecuritySettings value)
    {
        var panel = new StackPanel(); panel.Children.Add(Heading("Безопасность"));
        AddSwitch(panel, "encrypt", "Шифровать сценарии в релизе", value.EncryptScripts);
        AddSwitch(panel, "release_debug", "Включить консоль отладки в релизе", value.ReleaseDebugConsole);
        AddSwitch(panel, "reports", "Генерировать отчёты при краше", value.CrashReports);
        AddSwitch(panel, "plugins", "Разрешить плагины (.lua / .cs)", value.AllowPlugins);
        AddSwitch(panel, "network", "Разрешить внешние запросы", value.AllowNetwork);
        FileSystemInput.SelectedValue = value.FileSystem; AddField(panel, "Доступ к файловой системе", FileSystemInput);
        panel.Children.Add(Hint("При ограничении сети или файловой системы C#-плагины запрещены. Lua использует ограниченный API KNE. Шифрование затрудняет извлечение; пароль игроку не требуется."));
        return Card(panel);
    }
    private bool Flag(string key) => switches[key].IsChecked == true;
    private async Task SaveAllOptionsAsync()
    {
        JsonObject draft = MetadataInput.Draft();
        var value = new ProjectPerformanceSettings { Graphics = GraphicsInput.Value, FpsCounter = Flag("fps"), FpsCorner = (string?)CornerInput.SelectedValue ?? "top_right", StatisticsOverlay = Flag("stats"), LoadingIndicator = Flag("loading"), DebugMode = Flag("debug"), Preloading = Flag("preload"), PreloadScenes = (int?)PreloadInput.SelectedValue ?? 3, UnloadPreviousScene = Flag("unload"), MaxAsyncTasks = (int?)AsyncTasksInput.SelectedValue ?? 128, AudioBuffer = (string?)AudioBufferInput.SelectedValue ?? "balanced", SavesPath = SavesInput.Text.Trim() };
        value.PersistentLocation = (string?)PersistentLocationInput.SelectedValue ?? "local";
        value.UnavailableSaves = (string?)UnavailableSavesInput.SelectedValue ?? "read_only";
        value.ConsoleMode = (string?)ConsoleModeInput.SelectedValue ?? "embedded";
        value.ConsoleHotkey = ConsoleHotkeyInput.Text.Trim();
        value.DragDiagnostics = Flag("drag_diagnostics");
        value.ShaderDiagnostics = Flag("shader_diagnostics");
        value.RenderDiagnostics = Flag("render_diagnostics");
        value.SceneDiagnostics = Flag("scene_diagnostics");
        value.DisableReleaseStartupLog = Flag("disable_release_startup_log");
        value.DisableDefaultAnimations = Flag("default_animations_off");
        value.RenderProxy = (string?)RenderProxyInput.SelectedValue ?? "veldrid";
        value.SkiaBackend = (string?)SkiaBackendInput.SelectedValue ?? "cpu";
        value.AudioBackend = (string?)AudioBackendInput.SelectedValue ?? "naudio";
        var game = session.GameDraft(); game.AutoSave = Flag("autosave"); game.AutoSaveInterval = (string?)AutosaveInput.SelectedValue ?? "dialogue";
        if (!int.TryParse(RollbackInput.Text, out int rollback) || !int.TryParse(AutosaveActionsInput.Text, out int actions)) throw new InvalidDataException("Глубина отката и число действий должны быть целыми числами.");
        game.RollbackDepth = rollback; game.AutoSaveActions = actions; game.MenuMusic = MenuMusicInput.Text.Trim();
        game.StoryStartTransition = storyStartInput.Value; game.MainMenuReturnTransition = mainMenuReturnInput.Value;
        game.RightMousePriority = (string?)RightMousePriorityInput.SelectedValue ?? "pause_menu";
        game.ShowProjectLoadingNotice = Flag("project_loading_notice");
        var security = new ProjectSecuritySettings { EncryptScripts = Flag("encrypt"), ReleaseDebugConsole = Flag("release_debug"), CrashReports = Flag("reports"), AllowPlugins = Flag("plugins"), AllowNetwork = Flag("network"), FileSystem = (string?)FileSystemInput.SelectedValue ?? "full" };
        var written = await session.SaveAsync(value,game,ResolutionInput.SelectedValue as string,CustomWidthInput.Text,
            CustomHeightInput.Text,PaletteInput.SelectedValue as string ?? project.Engine.Theme.Palette,
            security,BuildInput.Value,BuildInput.InitialMetadata,draft,MetadataInput.Merge);
        BuildInput.Saved(written.Settings);
        MetadataInput.Saved(JsonNode.Parse(written.ProjectJson)!.AsObject());
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root)) if (child is DependencyObject node) { yield return node; foreach (var nested in Descendants(node)) yield return nested; }
    }
}
