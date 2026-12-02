// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using System.IO;
using System.Text.Json;

namespace KNE;

/// <summary>Compact project-wide graphics, runtime, diagnostics and storage preferences.</summary>
public sealed partial class ProjectParametersWindow : Window
{
    private readonly ProjectInfo project;
    internal GraphicsSettingsEditor GraphicsInput { get; } = new();
    internal TextBox TitleInput { get; } = new() { MaxLength = 128 };
    internal TextBox SavesInput { get; } = new();
    internal ComboBox CornerInput { get; } = GraphicsSettingsEditor.Choice(ProjectPerformanceSettings.Corners);
    internal ComboBox TextureInput => GraphicsInput.TextureInput;
    internal ComboBox AsyncTasksInput { get; } = GraphicsSettingsEditor.Choice(ProjectPerformanceSettings.AsyncTaskLimits);
    internal ComboBox AudioBufferInput { get; } = GraphicsSettingsEditor.Choice(ProjectPerformanceSettings.AudioBuffers);
    internal ComboBox RenderProxyInput { get; } = GraphicsSettingsEditor.Choice(ProjectPerformanceSettings.RenderProxies);
    internal ComboBox SkiaBackendInput { get; } = GraphicsSettingsEditor.Choice(ProjectPerformanceSettings.SkiaBackends);
    internal ComboBox AudioBackendInput { get; } = GraphicsSettingsEditor.Choice(ProjectPerformanceSettings.AudioBackends);
    internal Expander DangerZone { get; } = new() { Header = "Danger Zone", IsExpanded = false, Foreground = Brushes.IndianRed, FontWeight = FontWeights.SemiBold, Margin = new(0, 8, 0, 0) };
    internal Button DeleteProjectButton { get; } = DangerButton("Удалить проект");
    internal TextBlock DeleteCounter { get; } = new() { Visibility = Visibility.Collapsed, Foreground = Brushes.IndianRed, Margin = new(0, 5, 0, 0) };
    internal ProjectDeletionConfirmation DeletionConfirmation { get; } = new();
    internal bool DeletionRequested { get; private set; }
    internal Func<bool> ConfirmProjectDeletion { get; set; }
    internal Func<bool> ConfirmResetProgress { get; set; }
    internal Func<bool> ConfirmDeleteCrashReports { get; set; }
    internal Button DeleteCrashReportsButton { get; } = new() { Content = "Удалить отчёты об ошибках", HorizontalAlignment = HorizontalAlignment.Left };
    internal Button ResetPersistentButton { get; } = new() { Content = "Очистить глобальные переменные", HorizontalAlignment = HorizontalAlignment.Left };
    internal Func<bool> ConfirmResetPersistent { get; set; }
    private readonly Dictionary<string, CheckBox> switches = [];
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 6, 0, 0), FontSize = 11 };
    internal ProjectBuildSettingsEditor BuildInput { get; }
    internal string? ExternalEditorPath { get; init; }
    internal int Page { get; private set; }
    internal Button PreviousPage { get; } = new() { Content = "‹", Padding = new(12, 3, 12, 3), IsEnabled = false };
    internal Button NextPage { get; } = new() { Content = "›", Padding = new(12, 3, 12, 3) };
    private readonly ContentControl pageContent = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly List<UIElement> pages = [];
    private readonly TextBlock pageLabel = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new(8, 0, 8, 0), Width = 48, TextAlignment = TextAlignment.Center };
    public ProjectParametersWindow(ProjectInfo project, string? projectsStoragePath = null)
    {
        this.project = project; Title = "Параметры проекта · " + project.Title;
        BuildInput = new(project, projectsStoragePath) { Visibility = Visibility.Collapsed };
        Width = 780; Height = 840; MinWidth = 740; MinHeight = 680; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ConfirmProjectDeletion = () => ConfirmDangerAction("Удаление проекта",
            $"Удалить проект «{project.Title}» и все файлы в папке?\n{project.Path}\n\nНесохранённые изменения будут потеряны. После подтверждения нажмите кнопку ещё 72 раза. Внешняя папка сохранений не удаляется.");
        ConfirmResetProgress = () => ConfirmDangerAction("Сброс прогресса",
            "Удалить сохранения этого проекта из сохранённой папки? Настройки и посторонние файлы останутся. Действие нельзя отменить.");
        ConfirmDeleteCrashReports = () => KneMessageBox.Show(this, "Удалить отчёты об ошибках текущего проекта?",
            "Отчёты об ошибках", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
        ConfirmResetPersistent = () => KneMessageBox.Show(this,
            "Очистить глобальные переменные в текущем хранилище persistent? Слоты сохранений и счётчик запусков сохранятся.",
            "Глобальные переменные", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
        DeleteCrashReportsButton.Click += async (_, _) =>
        {
            if (!ConfirmDeleteCrashReports()) return;
            DeleteCrashReportsButton.IsEnabled = false;
            try { status.Text = "Удалено отчётов: " + await GameCrashReports.DeleteAsync(project); }
            catch (Exception error) { status.Text = error.Message; }
            finally { DeleteCrashReportsButton.IsEnabled = true; }
        };
        ResetPersistentButton.Click += async (_, _) => await ResetPersistentAsync();
        var value = PerformanceSettingsStore.LoadProject(project.Path);
        GraphicsInput.Children.Clear(); // Reuse the value/selection contract while placing its inputs in two columns.
        GraphicsInput.Value = value.Graphics;
        GraphicsInput.ApiInput.ItemsSource = GraphicsSettings.Apis.Select(option => option.Value == "auto" ? option with { Label = "Автоматически" } : option).ToArray();
        GraphicsInput.CacheLimitInput.ItemsSource = GraphicsSettings.CacheLimits.Select(option => option with { Label = option.Value + " МБ" }).ToArray();
        GraphicsInput.ApiInput.SelectedValue = value.Graphics.Api; GraphicsInput.CacheLimitInput.SelectedValue = value.Graphics.ResourceCacheLimitMb;
        CornerInput.ItemsSource = ProjectPerformanceSettings.Corners.Where(option => option.Value != "bottom_left" || value.FpsCorner == "bottom_left").OrderBy(option => option.Value == "top_right" ? 0 : option.Value == "top_left" ? 1 : 2).ToArray();
        CornerInput.SelectedValue = value.FpsCorner; AsyncTasksInput.SelectedValue = value.MaxAsyncTasks; AudioBufferInput.SelectedValue = value.AudioBuffer;
        RenderProxyInput.SelectedValue = value.RenderProxy;
        SkiaBackendInput.SelectedValue = value.SkiaBackend;
        SkiaBackendInput.IsEnabled = value.RenderProxy == "skia";
        RenderProxyInput.SelectionChanged += (_, _) => SkiaBackendInput.IsEnabled = (string?)RenderProxyInput.SelectedValue == "skia";
        AudioBackendInput.SelectedValue = value.AudioBackend;
        AudioBackendInput.ToolTip = "SDL3_mixer декодирует файлы самостоятельно. NAudio и OpenAL Soft используют декодер Windows.";
        AudioBufferInput.ToolTip = "25 / 75 / 150 мс на буфер для NAudio и OpenAL Soft. SDL3_mixer использует буфер аудиоустройства.";
        RenderProxyInput.ToolTip = "Подготавливает игровые слои. Пользовательские шейдеры исполняет Veldrid.";
        SkiaBackendInput.ToolTip = "Для SkiaSharp на CPU выберите сглаживание «Нет». Если выбранная конфигурация недоступна, игра перейдёт на Veldrid и покажет предупреждение.";
        GraphicsInput.ApiInput.ToolTip = "API Veldrid для пользовательских шейдеров и слоёв при использовании Veldrid.";
        AsyncTasksInput.ToolTip = "Максимум одновременно активных веток, включая основную. Применяется при следующем запуске сценария.";
        var body = new StackPanel();
        TitleInput.Text = project.Title;
        MetadataInput = new(project, BuildInput, TitleInput);
        InitializeOptions(project);
        var columns = new Grid(); columns.ColumnDefinitions.Add(new()); columns.ColumnDefinitions.Add(new() { Width = new GridLength(16) }); columns.ColumnDefinitions.Add(new());
        var graphics = new StackPanel(); graphics.Children.Add(Heading("Графика"));
        var graphicsFields = new StackPanel();
        AddField(graphicsFields, "Графический API", GraphicsInput.ApiInput);
        AddField(graphicsFields, "Ограничение FPS", GraphicsInput.FpsInput);
        AddField(graphicsFields, "Сглаживание", GraphicsInput.MsaaInput);
        AddField(graphicsFields, "Качество текстур", TextureInput);
        var presentationFields = new StackPanel();
        presentationFields.Children.Add(ResolutionFields());
        AddField(presentationFields, "Палитра проекта", PaletteInput);
        AddField(presentationFields, "Прокси рендеринга", RenderProxyInput);
        AddField(presentationFields, "Бэкенд SkiaSharp", SkiaBackendInput);
        ParameterLayout.Compact(graphicsFields);
        ParameterLayout.Compact(presentationFields);
        graphics.Children.Add(ParameterLayout.Columns(graphicsFields, presentationFields));
        GraphicsInput.VSyncInput.Margin = new(0);
        var disableAnimations = Switch("default_animations_off", "Удалить все стандартные анимации", value.DisableDefaultAnimations);
        disableAnimations.Margin = new(0);
        var graphicsSwitches = ParameterLayout.Columns(GraphicsInput.VSyncInput, disableAnimations);
        graphics.Children.Add(graphicsSwitches);
        var performance = new StackPanel(); performance.Children.Add(Heading("Производительность"));
        ((TextBlock)performance.Children[0]).Margin = new(0, 0, 0, 4);
        var resourceFields = new StackPanel();
        var processingFields = new StackPanel();
        var cache = new DockPanel { LastChildFill = true }; GraphicsInput.CacheLimitInput.MinWidth = 80; GraphicsInput.CacheLimitInput.Width = 90; DockPanel.SetDock(GraphicsInput.CacheLimitInput, Dock.Right);
        cache.Children.Add(GraphicsInput.CacheLimitInput); cache.Children.Add(GraphicsInput.LimitCacheInput); resourceFields.Children.Add(cache);
        cache.ToolTip = "Кэш хранит подготовленные ресурсы. Лимит не включает активные изображения и память драйвера. API готовит графику один раз; движение выполняет композитор WPF.";
        AddSwitch(resourceFields, "unload", "Выгружать ресурсы прошлой сцены", value.UnloadPreviousScene);
        var preloadRow = new DockPanel();
        var preloadCount = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var preloadLabel = new Label { Content = "Количество сцен", Target = PreloadInput, Padding = new(0),
            Margin = new(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetLabeledBy(PreloadInput, preloadLabel);
        PreloadInput.Width = 62;
        PreloadInput.Margin = new(0);
        preloadCount.Children.Add(preloadLabel);
        preloadCount.Children.Add(PreloadInput);
        DockPanel.SetDock(preloadCount, Dock.Right);
        preloadRow.Children.Add(preloadCount);
        AddSwitch(preloadRow, "preload", "Предзагрузка сцен", value.Preloading);
        resourceFields.Children.Add(preloadRow);
        AddField(processingFields, "Лимит асинхронных задач", AsyncTasksInput);
        AddField(processingFields, "Аудио буфер", AudioBufferInput);
        AddField(processingFields, "Аудиобэкенд", AudioBackendInput);
        ParameterLayout.Compact(resourceFields);
        ParameterLayout.Compact(processingFields);
        foreach (var row in processingFields.Children.OfType<Grid>())
        {
            row.Margin = new(0, 2, 0, 2);
            row.ColumnDefinitions[0].Width = new(0.50, GridUnitType.Star);
            row.ColumnDefinitions[1].Width = new(0.50, GridUnitType.Star);
        }
        performance.Children.Add(ParameterLayout.Columns(resourceFields, processingFields));
        var left = Card(graphics); var right = Card(performance); columns.Children.Add(left); columns.Children.Add(right); Grid.SetColumn(right, 2); body.Children.Add(columns);
        var console = new StackPanel(); console.Children.Add(Heading("Консоль"));
        AddField(console, "Режим отображения", ConsoleModeInput);
        AddField(console, "Клавиша или сочетание", ConsoleShortcutField());
        var diagnostics = new StackPanel(); diagnostics.Children.Add(Heading("Отладка и Диагностика"));
        var diagnosticGrid = new Grid(); diagnosticGrid.ColumnDefinitions.Add(new()); diagnosticGrid.ColumnDefinitions.Add(new());
        for (int i = 0; i < 3; i++) diagnosticGrid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var fpsRow = new DockPanel(); CornerInput.MinWidth = 130; CornerInput.Width = 155; DockPanel.SetDock(CornerInput, Dock.Right); fpsRow.Children.Add(CornerInput); AddSwitch(fpsRow, "fps", "Счётчик FPS", value.FpsCounter); Place(diagnosticGrid, fpsRow, 0, 0);
        Place(diagnosticGrid, Switch("stats", "Оверлей статистики (RAM, GPU, Draw Calls)", value.StatisticsOverlay), 0, 1);
        Place(diagnosticGrid, Switch("loading", "Показывать уведомление о выполнении", value.LoadingIndicator), 1, 0);
        Place(diagnosticGrid, Switch("debug", "Режим отладки (консоль при запуске)", value.DebugMode), 1, 1);
        var dragDiagnostics = Switch("drag_diagnostics", "Передвигать панель диагностики с помощью курсора", value.DragDiagnostics);

        diagnostics.Children.Add(diagnosticGrid); var diagnosticCard = Card(diagnostics); diagnosticCard.Margin = new(0, 10, 0, 0); body.Children.Add(diagnosticCard);
        var storage = new StackPanel(); storage.Children.Add(Heading("Сохранения"));
        var pathRow = new DockPanel(); var browse = new Button { Content = "Выбрать...", Margin = new(8, 0, 0, 0), Padding = new(10, 5, 10, 5) }; DockPanel.SetDock(browse, Dock.Right); pathRow.Children.Add(browse);
        SavesInput.Text = value.SavesPath; SavesInput.Padding = new(5); pathRow.Children.Add(SavesInput); storage.Children.Add(pathRow);
        browse.Click += (_, _) => { var dialog = new OpenFolderDialog(); if (dialog.ShowDialog(this) == true) SavesInput.Text = dialog.FolderName; };
        storage.Children.Add(Hint("Относительный путь считается от проекта. При смене папки существующие сохранения не переносятся."));
        AddField(storage, "Расположение persistent", PersistentLocationInput);
        AddField(storage, "Если запись недоступна", UnavailableSavesInput);
        UnavailableSavesInput.ToolTip = "Профиль Portable продолжает работу без записи при недоступной папке.";
        AddField(storage, "Максимальная история действий (глубина отката)", RollbackInput);
        AddSwitch(storage, "autosave", "Автосохранение", project.Engine.Game.AutoSave);
        AddField(storage, "Интервал", AutosaveInput); AddField(storage, "Каждые N действий", AutosaveActionsInput);
        AddField(storage, "Фоновая музыка по умолчанию (главное меню, необязательно)", MusicRow());
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 8, 0, 0) };
        var save = new Button { Content = "Сохранить", Foreground = Brushes.White, Padding = new(16, 7, 16, 7) }; save.SetResourceReference(BackgroundProperty, "KNE.AccentBrush");
        var cancel = new Button { Content = "Отмена", Background = new SolidColorBrush(Color.FromRgb(65, 62, 74)), Foreground = Brushes.WhiteSmoke, Margin = new(8, 0, 0, 0), Padding = new(16, 7, 16, 7), IsCancel = true };
        save.Click += async (_, _) => { try { await SaveAsync(); DialogResult = true; } catch (Exception error) { status.Text = error.Message; } }; cancel.Click += (_, _) => Close();
        footer.Children.Add(save); footer.Children.Add(cancel);
        var storageCard = Card(storage); storageCard.Margin = new(0, 10, 0, 0); body.Children.Add(storageCard);
        var danger = new StackPanel { Margin = new(0, 7, 0, 0) };
        danger.Children.Add(Hint("Удаление проекта удаляет все файлы его папки и несохранённые изменения. Отмена или сворачивание этого раздела сбрасывает счётчик."));
        var dangerActions = new WrapPanel(); var reset = DangerButton("Удалить все сохранения"); reset.Margin = new(0, 0, 8, 0); dangerActions.Children.Add(reset); dangerActions.Children.Add(DeleteProjectButton); danger.Children.Add(dangerActions); danger.Children.Add(DeleteCounter);
        reset.Click += async (_, _) => { if (!ConfirmResetProgress()) return; try { status.Text = "Удалено сохранений: " + await new GameSaveStore(project.Path).DeleteAllProgressAsync(); } catch (Exception error) { status.Text = error.Message; } };
        DeleteProjectButton.Click += (_, _) =>
        {
            if (!DeletionConfirmation.IsArmed) { if (!ConfirmProjectDeletion()) return; DeletionConfirmation.Begin(); }
            else if (DeletionConfirmation.RecordClick()) { DeletionRequested = true; Close(); return; }
            DeleteCounter.Text = "Осталось нажатий: " + DeletionConfirmation.Remaining; DeleteCounter.Visibility = Visibility.Visible;
        };
        DangerZone.Content = danger; DangerZone.Collapsed += (_, _) => ResetDeletion(); body.Children.Add(DangerZone); body.Children.Add(status);
        var securityCard = SecurityCard(project.Engine.Security);
        body.Children.Clear();
        ParameterLayout.Compact(graphics); ParameterLayout.Compact(console); ParameterLayout.Compact(storage);
        graphicsSwitches.Margin = new(0, 6, 0, 0);
        foreach (var row in console.Children.OfType<Grid>())
        {
            row.ColumnDefinitions[0].Width = new(.50, GridUnitType.Star);
            row.ColumnDefinitions[1].Width = new(.50, GridUnitType.Star);
        }
        diagnosticGrid.Children.Clear();
        foreach (string key in new[] { "fps", "stats", "loading", "debug" })
        {
            var check = switches[key]; if (check.Parent is Panel parent) parent.Children.Remove(check); diagnostics.Children.Add(check);
        }
        diagnostics.Children.Remove(diagnosticGrid); fpsRow.Children.Remove(CornerInput); AddField(diagnostics, "Угол счётчика FPS", CornerInput); CornerInput.Width = double.NaN; CornerInput.MinWidth = 0;
        AddSwitch(diagnostics, "shader_diagnostics", "Активные пользовательские шейдеры", value.ShaderDiagnostics);
        AddSwitch(diagnostics, "render_diagnostics", "Прокси и API рендеринга", value.RenderDiagnostics);
        AddSwitch(diagnostics, "scene_diagnostics", "Файл и функция сцены", value.SceneDiagnostics);
        diagnostics.Children.Add(DeleteCrashReportsButton); diagnostics.Children.Add(ResetPersistentButton);
        diagnostics.Children.Add(DangerZone); ParameterLayout.Compact(diagnostics);
        columns.Children.Clear();
        ParameterLayout.Compact((Panel)securityCard.Child);
        foreach (Border card in BuildInput.Children.OfType<Border>()) { card.Padding = new(8); card.Margin = new(0, 0, 0, 4); ParameterLayout.Compact((Panel)card.Child); }
        foreach (FrameworkElement card in new FrameworkElement[] { storageCard, diagnosticCard, securityCard }) card.Margin = new(0);
        foreach (var panel in new[] { console, storage, diagnostics, (Panel)securityCard.Child }) ParameterLayout.SpreadFields(panel);
        right.Padding = new(12, 5, 12, 5);
        diagnostics.Children.Insert(1, dragDiagnostics);
        var buildCards = BuildInput.Children.OfType<Border>().ToArray();
        foreach (var card in buildCards) { ParameterLayout.SpreadFields((Panel)card.Child); }
        var runtimePage = ParameterLayout.Cards(left, right, Card(console), MenuSettingsCard());
        foreach (FrameworkElement card in runtimePage.Children) card.Margin = new(0, 0, 0, 6);
        pages.Add(runtimePage);
        pages.Add(ParameterLayout.Cards(storageCard, diagnosticCard));
        pages.Add(ParameterLayout.Cards(BuildInput, securityCard));
        var metadataCard = Card(MetadataInput);
        metadataCard.Margin = new(12, 0, 12, 8);
        pages.Add(metadataCard);
        MetadataInput.OpenExternalEditor.Click += (_, _) =>
        {
            try { using var process = System.Diagnostics.Process.Start(MetadataInput.ExternalEditorStartInfo(ExternalEditorPath)); }
            catch (Exception error) { status.Text = "Не удалось открыть project.json: " + error.Message; }
        };
        var pager = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 10, 0, 0) };
        pager.Children.Add(PreviousPage); pager.Children.Add(pageLabel); pager.Children.Add(NextPage);
        PreviousPage.Click += (_, _) => ShowPage(Page - 1); NextPage.Click += (_, _) => ShowPage(Page + 1);
        Closed += (_, _) => { if (!DeletionRequested) ResetDeletion(); };
        body.Children.Remove(status);
        var bottom = new StackPanel(); bottom.Children.Add(status); bottom.Children.Add(footer); bottom.Children.Add(pager);
        var root = new DockPanel { Margin = new(12) }; DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom); root.Children.Add(pageContent); Content = root; ShowPage(0);
        foreach (var text in Descendants(columns).OfType<TextBlock>()) text.TextWrapping = TextWrapping.Wrap;
        foreach (var check in switches.Values) if (check.Content is string label) check.Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap };
        CornerInput.Margin = new(0, 3, 0, 5);
    }
    internal void ShowPage(int page)
    {
        Page = Math.Clamp(page, 0, pages.Count - 1); ResetDeletion(); DangerZone.IsExpanded = false;
        pageContent.Content = pages[Page]; BuildInput.Visibility = Visibility.Visible;
        PreviousPage.IsEnabled = Page > 0; NextPage.IsEnabled = Page + 1 < pages.Count;
        pageLabel.Text = (Page + 1) + " / " + pages.Count;
    }
    private void ResetDeletion() { DeletionConfirmation.Cancel(); DeleteCounter.Visibility = Visibility.Collapsed; DeleteCounter.Text = ""; }
    private CheckBox Switch(string key, string label, bool value) { var input = new CheckBox { Content = label, IsChecked = value, FontWeight = FontWeights.Normal, Margin = new(0, 6, 8, 6), VerticalAlignment = VerticalAlignment.Center }; switches[key] = input; return input; }
    private void AddSwitch(Panel body, string key, string label, bool value) => body.Children.Add(Switch(key, label, value));
    private static void Place(Grid grid, UIElement child, int row, int column)
    {
        if (column == 1 && child is FrameworkElement element) { var margin = element.Margin; element.Margin = new(margin.Left + 8, margin.Top, margin.Right, margin.Bottom); }
        Grid.SetRow(child, row); Grid.SetColumn(child, column); grid.Children.Add(child);
    }
    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 15, Margin = new(0, 0, 0, 8) };
    private static TextBlock Hint(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = .65, FontWeight = FontWeights.Normal, FontSize = 10, Margin = new(0, 3, 0, 6) };
    private static Border Card(UIElement child) { var result = new Border { Child = child, Padding = new(12), CornerRadius = new(8), BorderThickness = new(1) }; result.SetResourceReference(Border.BackgroundProperty, "Editor.Surface"); result.SetResourceReference(Border.BorderBrushProperty, "Editor.Border"); return result; }
    private bool ConfirmDangerAction(string title, string message)
    {
        var dialog = new Window
        {
            Title = title, Owner = this, Width = 460, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize
        };
        if (Resources.Contains("Editor.Background"))
        {
            dialog.Resources.MergedDictionaries.Add(Resources);
            dialog.SetResourceReference(BackgroundProperty, "Editor.Background");
            dialog.SetResourceReference(ForegroundProperty, "Editor.Text");
        }
        else EditorTheme.Apply(dialog, "kne");

        var body = new StackPanel { Margin = new Thickness(18) };
        body.Children.Add(new ScrollViewer
        {
            MaxHeight = 250, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }
        });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 14, 0, 0) };
        var yes = new Button { Content = "Да", MinWidth = 76, Padding = new(12, 5, 12, 5) };
        var no = new Button { Content = "Нет", IsDefault = true, IsCancel = true, MinWidth = 76, Padding = new(12, 5, 12, 5), Margin = new(8, 0, 0, 0) };
        yes.Click += (_, _) => dialog.DialogResult = true;
        no.Click += (_, _) => dialog.DialogResult = false;
        actions.Children.Add(yes);
        actions.Children.Add(no);
        body.Children.Add(actions);
        dialog.Content = body;
        dialog.Loaded += (_, _) => no.Focus();
        return dialog.ShowDialog() == true;
    }

    private static Button DangerButton(string content) => new() { Content = content, Background = Brushes.DarkRed, Foreground = Brushes.White, BorderBrush = Brushes.IndianRed, Padding = new(12, 6, 12, 6) };
    private static void AddField(Panel body, string label, UIElement input) { body.Children.Add(new TextBlock { Text = label, FontSize = 12 }); body.Children.Add(input); }
    internal Task SaveAsync() => SaveAllOptionsAsync();

    internal async Task ResetPersistentAsync()
    {
        if (!ResetPersistentButton.IsEnabled || !ConfirmResetPersistent()) return;
        ResetPersistentButton.IsEnabled = false;
        try
        {
            await Task.Run(() =>
            {
                var active = PerformanceSettingsStore.LoadProject(project.Path);
                var directories = GameSystemServices.PersistentDirectories(project.Path, active.ResolveSavesPath(project.Path));
                new PersistentGameStore(directories.For(active.PersistentLocation)).ClearValues();
            });
            status.Text = "Глобальные переменные очищены.";
        }
        catch (Exception error) { status.Text = error.Message; }
        finally { ResetPersistentButton.IsEnabled = true; }
    }
}
