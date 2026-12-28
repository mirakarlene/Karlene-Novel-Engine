// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace KNE;

public partial class MainWindow
{
    private readonly List<string> applicationPluginDraft = [];
    private readonly HashSet<string> disabledApplicationPluginDraft = new(StringComparer.OrdinalIgnoreCase);
    private string? applicationPluginLoadError;
    private const int pluginGreen = 0x4EBB78;
    private const int pluginYellow = 0xDFAE43;
    private const int pluginRed = 0xE15E68;
    private const int pluginGray = 0x91919B;
    private readonly Dictionary<string, ApplicationPluginLoad> lastApplicationPluginLoads = new(StringComparer.OrdinalIgnoreCase);
    internal sealed record ApplicationPluginEntry(string Name, string Path, string Status, int Rgb,
        string Summary, string Detail, PluginMetadata? Metadata)
    {
        public Brush StatusBrush => PluginStatusBrush(Rgb);
    }
    private string SelectedPluginSandbox => PluginSandboxStrict.IsChecked == true ? PluginSandbox.Strict :
        PluginSandboxTrusted.IsChecked == true ? PluginSandbox.Trusted : PluginSandbox.Limited;
    private int settingsPage;
    private void SetSettingsPage(int page)
    {
        settingsPage = Math.Clamp(page, 0, 3);
        GeneralSettingsPage.Visibility = settingsPage == 0 ? Visibility.Visible : Visibility.Collapsed;
        BehaviorSettingsPage.Visibility = settingsPage == 1 ? Visibility.Visible : Visibility.Collapsed;
        ProjectsRenderSettingsPage.Visibility = settingsPage == 2 ? Visibility.Visible : Visibility.Hidden;
        PluginsSettingsPage.Visibility = settingsPage == 3 ? Visibility.Visible : Visibility.Collapsed;
        PluginGlobalSettings.Visibility = settingsPage == 3 ? Visibility.Visible : Visibility.Hidden;
        PreviousSettingsPageButton.IsEnabled = settingsPage > 0;
        NextSettingsPageButton.IsEnabled = settingsPage < 3;
        SettingsPageLabel.Text = $"{settingsPage + 1} / 4 · " + new[] { "Сохранение и горячие клавиши", "Поведение и уведомления", "Проекты и Рендер", "Плагины" }[settingsPage];
    }
    private void PreviousSettingsPage_Click(object sender, RoutedEventArgs e) => SetSettingsPage(settingsPage - 1);
    private void NextSettingsPage_Click(object sender, RoutedEventArgs e) => SetSettingsPage(settingsPage + 1);
    private void ApplicationPluginsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PluginNameText == null) return; // Selection may change while XAML is being initialized.
        PluginNameText.Text = "Выберите плагин";
        PluginAuthorText.Text = PluginCreatedAtText.Text = PluginLanguageText.Text = PluginReadmeText.Text = PluginLicenseText.Text = PluginMetadataStatus.Text = "";
        PluginVersionText.Text = PluginCreatedWithText.Text = PluginCompatibilityText.Text = PluginPermissionsText.Text = "";
        PluginCardActions.IsEnabled = ApplicationPluginsList.SelectedItem is ApplicationPluginEntry;
        if (ApplicationPluginsList.SelectedItem is not ApplicationPluginEntry entry) return;
        PluginNameText.Text = entry.Name;
        PluginLanguageText.Text = Path.GetExtension(entry.Path).Equals(".lua", StringComparison.OrdinalIgnoreCase) ? "Lua" : "C#";
        bool disabled = disabledApplicationPluginDraft.Contains(entry.Path);
        TogglePluginButton.Content = disabled ? "Включить" : "Отключить";
        bool exists = File.Exists(entry.Path);
        OpenPluginSourceButton.IsEnabled = TestPluginButton.IsEnabled = exists;
        ReloadPluginButton.IsEnabled = exists && !disabled;
        PluginMetadataStatus.Text = entry.Detail == entry.Path ? "" : entry.Detail;
        if (entry.Metadata is not { } metadata) return;
        PluginAuthorText.Text = metadata.Author;
        PluginCreatedAtText.Text = metadata.CreatedAt;
        PluginReadmeText.Text = metadata.Readme;
        PluginLicenseText.Text = metadata.License;
        var declaration = metadata.Declarations;
        PluginVersionText.Text = declaration.Version ?? "Не указана";
        PluginCreatedWithText.Text = declaration.CreatedWithKne ?? "Не указана";
        string current = PluginDeclarations.CurrentKneVersion;
        PluginCompatibilityText.Text = !declaration.HasCompatibilityRange ? "" :
            declaration.IsCompatible ? $"Совместим с KNE {current}" : $"KNE {current} вне диапазона совместимости";
        PluginPermissionsText.Text = declaration.Permissions switch
        {
            null => "Не указаны",
            PluginPermission.None => "Нет",
            { } permissions => string.Join(Environment.NewLine, PluginDeclarations.PermissionLabels
                .Where(entry => permissions.HasFlag(entry.Permission)).Select(entry => "• " + entry.Label))
        };
    }
    private static Brush PluginStatusBrush(int rgb)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }
    private ApplicationPluginEntry DescribeApplicationPlugin(string path) =>
        DescribePlugin(path,disabledApplicationPluginDraft.Contains(path));

    internal ApplicationPluginEntry DescribePlugin(string path,bool disabled)
    {
        string name = Path.GetFileName(path);
        if (!File.Exists(path))
            return new(name, path, disabled ? "Отключён" : "Ошибка загрузки", disabled ? pluginGray : pluginRed,
                "Добавляет: не указано", "Файл не найден: " + path, null);
        PluginMetadata? metadata = null;
        string? metadataError = null;
        try
        {
            metadata = PluginMetadata.Read(path);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { metadataError = "Не удалось прочитать сведения о плагине: " + error.Message; }
        ApplicationPluginEntry Entry(string status, int brush, string? detail = null) =>
            new(metadata?.Name ?? name, path, status, brush, metadata?.Declarations.Summary ?? "Добавляет: не указано",
                detail ?? path, metadata);
        if (disabled) return Entry("Отключён", pluginGray, metadataError);
        if (!EngineLaunch.PluginsEnabled) return Entry("Безопасный режим", pluginYellow, "Перезапустите KNE с разрешёнными плагинами.");
        if (!settings.ActiveApplicationPlugins.Contains(path, StringComparer.OrdinalIgnoreCase))
            return Entry("Ожидает сохранения", pluginYellow, metadataError);
        if (lastApplicationPluginLoads.TryGetValue(path, out var loaded))
        {
            if (loaded.Error != null) return Entry("Ошибка загрузки", pluginRed, loaded.Error);
            if (loaded.Blocked) return Entry("Загрузка запрещена", pluginYellow, loaded.Warning);
            if (editorPlugins != null && loaded.Loaded)
            {
                string? warning = loaded.Warning ?? metadataError;
                return warning == null ? Entry("Активен", pluginGreen) : Entry("С предупреждением", pluginYellow, warning);
            }
        }
        return Entry("Не загружен", pluginYellow, metadataError ?? applicationPluginLoadError);
    }
    private void ResetApplicationPluginDraft()
    {
        applicationPluginDraft.Clear(); applicationPluginDraft.AddRange(settings.ApplicationPlugins);
        disabledApplicationPluginDraft.Clear(); disabledApplicationPluginDraft.UnionWith(settings.DisabledApplicationPlugins);
        PluginSandboxStrict.IsChecked = settings.PluginSandboxMode == PluginSandbox.Strict;
        PluginSandboxLimited.IsChecked = settings.PluginSandboxMode == PluginSandbox.Limited;
        PluginSandboxTrusted.IsChecked = settings.PluginSandboxMode == PluginSandbox.Trusted;
        RefreshApplicationPluginList();
    }
    private void RefreshApplicationPluginList()
    {
        string? selected = (ApplicationPluginsList.SelectedItem as ApplicationPluginEntry)?.Path;
        bool pending = HasPluginDraftChanges;
        var entries = applicationPluginDraft.Select(DescribeApplicationPlugin).ToArray();
        ApplicationPluginsList.ItemsSource = entries;
        ApplicationPluginsList.SelectedItem = entries.FirstOrDefault(entry => entry.Path.Equals(selected, StringComparison.OrdinalIgnoreCase)) ?? entries.FirstOrDefault();
        ApplicationPluginsStatus.Text = applicationPluginLoadError != null && !pending ? "Не удалось загрузить плагины: " + applicationPluginLoadError
            : entries.Length == 0 ? "Плагины не подключены. Добавьте файл .lua или .cs."
            : $"Подключено файлов: {entries.Length}." + (pending ? " Есть несохранённые изменения." : "");
    }
    private bool HasPluginDraftChanges => !applicationPluginDraft.SequenceEqual(settings.ApplicationPlugins, StringComparer.OrdinalIgnoreCase) ||
        !disabledApplicationPluginDraft.SetEquals(settings.DisabledApplicationPlugins) || SelectedPluginSandbox != settings.PluginSandboxMode;
    private void AddApplicationPluginFiles(IEnumerable<string> paths)
    {
        // Validate the entire selection before changing the draft. Files are never copied or executed here.
        var additions = paths.Select(ApplicationPluginFiles.Validate).ToArray();
        var next = applicationPluginDraft.Concat(additions).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (next.Length > ApplicationPluginFiles.MaximumCount) throw new ArgumentException("Можно подключить не более 64 плагинов KNE.");
        applicationPluginDraft.Clear(); applicationPluginDraft.AddRange(next);
        RefreshApplicationPluginList();
    }
    private async void AddApplicationPlugin_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Подключить плагины KNE", Filter = "Плагины KNE (*.lua;*.cs)|*.lua;*.cs|Lua (*.lua)|*.lua|C# (*.cs)|*.cs", Multiselect = true };
        if (dialog.ShowDialog(this) == true)
            await RunOperationAsync(() => { AddApplicationPluginFiles(dialog.FileNames); return Task.CompletedTask; }, "Добавление плагинов…");
    }
    private async void CreateApplicationPlugin_Click(object sender, RoutedEventArgs e)
    {
        if (applicationPluginDraft.Count >= ApplicationPluginFiles.MaximumCount)
        {
            ApplicationPluginsStatus.Text = "Можно подключить не более 64 плагинов KNE.";
            return;
        }
        var picker = new Window { Owner = this, Title = "Создать плагин", WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false };
        EditorTheme.Apply(picker, settings.Theme);
        string? extension = null;
        var choices = new StackPanel { Margin = new Thickness(18), Orientation = Orientation.Horizontal };
        foreach (var (label, value) in new[] { ("C#", ".cs"), ("Lua", ".lua") })
        {
            var button = new Button { Content = label, Padding = new Thickness(24, 8, 24, 8), Margin = new Thickness(4) };
            button.Click += (_, _) => { extension = value; picker.DialogResult = true; };
            choices.Children.Add(button);
        }
        picker.Content = choices;
        if (picker.ShowDialog() != true || extension == null) return;
        await SavePluginTemplateAsync(extension,path =>
        {
            AddApplicationPluginFiles([path]);
            ApplicationPluginsList.SelectedItem = ApplicationPluginsList.Items.OfType<ApplicationPluginEntry>()
                .FirstOrDefault(entry => entry.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        });
    }

    private async Task SavePluginTemplateAsync(string extension,Action<string> add)
    {
        var save = new SaveFileDialog { Title = "Создать плагин", Filter = $"Плагин KNE (*{extension})|*{extension}",
            DefaultExt = extension, AddExtension = true, OverwritePrompt = false };
        if (save.ShowDialog(this) != true) return;
        await RunOperationAsync(() =>
        {
            if (!Path.GetExtension(save.FileName).Equals(extension, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Используйте расширение " + extension + ".");
            PluginTemplates.Create(save.FileName, settings.UserName);
            add(save.FileName);
            OpenPluginSource(save.FileName);
            return Task.CompletedTask;
        }, "Создание плагина…");
    }
    private void OpenPluginSource(string source) =>
        launchProjectScript(EditorLauncher.CreateStartInfo(settings.EditorPath, ApplicationPluginFiles.Validate(source)));

    private async void OpenPluginSource_Click(object sender, RoutedEventArgs e)
    {
        if (ApplicationPluginsList.SelectedItem is not ApplicationPluginEntry entry) return;
        await RunOperationAsync(() => { OpenPluginSource(entry.Path); return Task.CompletedTask; }, "Открытие плагина…");
    }
    private async void TestPlugin_Click(object sender, RoutedEventArgs e)
    {
        if (ApplicationPluginsList.SelectedItem is not ApplicationPluginEntry entry) return;
        string mode = SelectedPluginSandbox;
        await RunOperationAsync(async () =>
        {
            await PluginTestSession.RunAsync(entry.Path, mode, lifetime.Token);
            ApplicationPluginsStatus.Text = $"Тестовая сессия плагина «{entry.Name}» завершилась успешно.";
        }, "Тестирование плагина…");
    }
    private void TogglePlugin_Click(object sender, RoutedEventArgs e)
    {
        if (ApplicationPluginsList.SelectedItem is not ApplicationPluginEntry entry) return;
        if (!disabledApplicationPluginDraft.Add(entry.Path)) disabledApplicationPluginDraft.Remove(entry.Path);
        RefreshApplicationPluginList();
    }
    private void ReloadPlugin_Click(object sender, RoutedEventArgs e)
    {
        if (ApplicationPluginsList.SelectedItem is ApplicationPluginEntry entry)
            RequestApplicationPluginReload(entry.Path);
    }
    private void ReloadAllPlugins_Click(object sender, RoutedEventArgs e) => RequestApplicationPluginReload(null);
    private void RequestApplicationPluginReload(string? source)
    {
        var error = ReloadFromProfile(source,HasPluginDraftChanges);
        if (error != "") ApplicationPluginsStatus.Text = error;
    }

    private string ReloadFromProfile(string? source,bool changed)
    {
        if (!EngineLaunch.PluginsEnabled)
        {
            return "Для перезагрузки плагинов сначала перезапустите KNE с разрешёнными плагинами.";
        }
        if (changed)
        {
            return "Сохраните изменения списка и режима песочницы перед перезагрузкой.";
        }
        if (source != null && lastApplicationPluginLoads.TryGetValue(source, out var result) && result.Blocked)
        {
            return result.Warning ?? "";
        }
        if (ConfirmApplicationPluginReload()) ReloadApplicationPlugins();
        return applicationPluginLoadError ?? "";
    }
    private bool ConfirmApplicationPluginReload()
    {
        bool pluginTabsOpen = Session.Tabs.Any(tab => tab.Kind == Workspaces.TabKind.Plugin);
        RemoveExitedPlaytests();
        bool gameRunning = projectPlaytests.Count != 0 || Application.Current?.Windows.OfType<IPlayerWindow>().Any(window => window.IsVisible) == true;
        return (!pluginTabsOpen && !gameRunning) || KneMessageBox.Show(this,
            "KNE пересоберёт общий реестр плагинов. Открытые вкладки плагинов закроются. Уже запущенная игра получит изменения после перезапуска.",
            "Перезагрузка плагинов", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK;
    }
    private void RemoveApplicationPlugin_Click(object sender, RoutedEventArgs e)
    {
        if (ApplicationPluginsList.SelectedItem is not ApplicationPluginEntry entry) return;
        int index = ApplicationPluginsList.SelectedIndex;
        applicationPluginDraft.RemoveAll(path => path.Equals(entry.Path, StringComparison.OrdinalIgnoreCase));
        disabledApplicationPluginDraft.Remove(entry.Path);
        RefreshApplicationPluginList();
        ApplicationPluginsList.SelectedIndex = Math.Min(index, ApplicationPluginsList.Items.Count - 1);
    }
    private void ReloadApplicationPlugins()
    {
        applicationPluginLoadError = null;
        lastApplicationPluginLoads.Clear();
        if (currentProject != null)
        {
            currentProject.ApplicationPlugins = settings.ActiveApplicationPlugins.ToArray();
            currentProject.PluginSandboxMode = settings.PluginSandboxMode;
            currentProject.DisabledApplicationPlugins = settings.DisabledApplicationPlugins.ToArray();
        }
        UnloadEditorPlugins();
        try { LoadEditorPlugins(Project?.Path); }
        catch (Exception error) { applicationPluginLoadError = error.Message; OperationStatus.Text = "Не удалось загрузить плагины: " + error.Message; }
        // A failed load removes the old catalog. Publish a fallback only after
        // that failure, so an ordinary reload keeps the current palette.
        if (editorPlugins == null && applicationPluginLoadError != null) RefreshThemeChoices();
        RefreshApplicationPluginList();
    }
}
