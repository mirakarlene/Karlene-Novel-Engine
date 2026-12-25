// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Win32;

namespace KNE;

/// <summary>Full-size, scrollable editor preferences; no scaling of existing settings pages.</summary>
public sealed class GeneralSettingsEditor : ScrollViewer
{
    internal TextBox BackupPath { get; } = new();
    internal ComboBox BackupFrequency { get; } = Choice([(-1, "При каждом сохранении проекта"), (120, "Раз в два часа"), (60, "Раз в час"), (30, "Раз в 30 минут"), (10, "Раз в 10 минут"), (0, "Вручную (только по кнопке)")]);
    internal ComboBox BackupCopies { get; } = Choice(EditorPreferences.BackupLimits.Select(n => (n, n.ToString())));
    internal CheckBox ExtendedSceneBlockLimit { get; } = Check("Увеличить лимит блоков до 1000 на сцену");
    internal ComboBox BlockGlowInput { get; } = GraphicsSettingsEditor.Choice([
        new GraphicsOption<BlockGlowMode>(BlockGlowMode.Off, "Отключить"), new(BlockGlowMode.Weak, "Слабое"),
        new(BlockGlowMode.Medium, "Среднее"), new(BlockGlowMode.Squares, "Квадратные лампочки")]);
    internal ComboBox BlockGlowSmoothingInput { get; } = GraphicsSettingsEditor.Choice([
        new GraphicsOption<bool>(false, "Отключить"), new(true, "Включить")]);
    internal ComboBox ShaderGradientInput { get; } = GraphicsSettingsEditor.Choice([
        new GraphicsOption<bool>(true, "Динамичный"), new(false, "Статичный")]);
    internal ComboBox ChoiceBadgeInput { get; } = GraphicsSettingsEditor.Choice([
        new GraphicsOption<bool>(false, "Кружки"), new(true, "Номер")]);
    internal ComboBox ChoiceExpandInput { get; } = GraphicsSettingsEditor.Choice([
        new GraphicsOption<bool>(false, "Шестерёнка"), new(true, "Шеврон")]);
    internal ComboBox AutosaveInterval { get; } = Choice([(1, "1 минута"), (5, "5 минут"), (10, "10 минут"), (30, "30 минут"), (0, "Отключено")]);
    internal ComboBox HistoryLimit { get; } = Choice(EditorPreferences.HistoryLimits.Select(n => (n, n.ToString())));
    internal CheckBox KeepHistory { get; } = Check("Сохранять историю изменений");
    internal ComboBox Startup { get; } = GraphicsSettingsEditor.Choice([new GraphicsOption<string>("home", "Открыть главный экран"), new("last", "Открыть последний проект"), new("project", "Открыть назначенный проект"), new("new_scene", "Создать новую пустую сцену в назначенном проекте"), new("settings", "Открыть экран настроек")]);
    internal TextBox StartupProject { get; } = new() { IsReadOnly = true };
    internal ComboBox PlayerShell { get; } = GraphicsSettingsEditor.Choice([
        new GraphicsOption<string>("wpf", "WPF"), new("lidara", "Lidara.UI")]);
    internal ComboBox PlayerApi { get; } = GraphicsSettingsEditor.Choice([
        new GraphicsOption<string>("auto", "Автоматически"), new("vulkan", "Vulkan"), new("opengl", "OpenGL")]);
    internal CheckBox AllowMultipleInstances { get; } = Check("Разрешить открытие нескольких KNE одновременно");
    internal CheckBox SoundEnabled { get; } = Check("Звуковые сигналы");
    internal ComboBox Sound { get; } = GraphicsSettingsEditor.Choice([new GraphicsOption<string>("quiet", "Тихий"), new("standard", "Стандартный"), new("loud", "Громкий"), new("custom", "Свой файл")]);
    internal TextBox SoundFile { get; } = new() { IsReadOnly = true };
    internal CheckBox Toasts { get; } = Check("Визуальные тосты (Windows Action Center)");
    internal CheckBox Aggregate { get; } = Check("Группировать похожие уведомления");
    internal CheckBox Minimized { get; } = Check("Когда программа свёрнута");
    internal CheckBox Tips { get; } = Check("Некритичные уведомления (советы, напоминания)");
    internal CheckBox Breaks { get; } = Check("Включить напоминания о перерыве");
    internal ComboBox BreakInterval { get; } = Choice([(30, "30 минут"), (45, "45 минут"), (60, "1 час"), (90, "1.5 часа"), (120, "2 часа")]);
    internal ComboBox BreakType { get; } = GraphicsSettingsEditor.Choice([new GraphicsOption<string>("soft", "Мягкое (уведомление)"), new("strict", "Строгое (блокировка интерфейса)")]);
    internal ComboBox BreakDuration { get; } = Choice(EditorPreferences.BreakDurations.Select(n => (n, n + " минут")));
    internal CheckBox WorkTime { get; } = Check("Показывать время работы в статус-баре");
    internal Dictionary<string, string> Hotkeys { get; private set; } = [];
    internal Func<Task>? BackupRequested { get; set; }
    internal Func<Task>? ClearRecentBlocksRequested { get; set; }
    internal Func<Task>? HistoryRequested { get; set; }
    internal Func<Task>? TestNotificationRequested { get; set; }
    internal Action? ResetWorkRequested { get; set; }
    internal Func<string>? ThemeProvider { get; set; }
    internal TextBlock Status { get; } = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 0) };
    internal ScrollViewer BehaviorPage { get; } = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    internal TextBlock BehaviorStatus { get; } = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 0) };
    private readonly FrameworkElement projectRow, soundRow;
    public GeneralSettingsEditor()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto; HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        var (grid, left, right) = Columns(); Content = grid;
        grid.HorizontalAlignment = HorizontalAlignment.Stretch;
        grid.SetBinding(MinHeightProperty, new Binding(nameof(ViewportHeight)) { Source = this });
        var (behaviorGrid, behaviorLeft, behaviorRight) = Columns(); BehaviorPage.Content = behaviorGrid;
        behaviorGrid.HorizontalAlignment = HorizontalAlignment.Stretch;
        behaviorGrid.SetBinding(MinHeightProperty, new Binding(nameof(ViewportHeight)) { Source = BehaviorPage });
        var backup = Section(left, "Резервное копирование"); Field(backup, "Путь хранения", PathRow(BackupPath, "Выбрать…", () => BrowseFolder(BackupPath)));
        var storageHint = Hint("Резервные копии хранятся отдельно от проектов. При перемещении хранилища проекты не перемещаются автоматически");
        backup.Children.Add(storageHint);
        var backupPolicy = new Grid();
        backupPolicy.ColumnDefinitions.Add(new() { Width = new GridLength(1.4, GridUnitType.Star) });
        backupPolicy.ColumnDefinitions.Add(new() { Width = new GridLength(12) });
        backupPolicy.ColumnDefinitions.Add(new());
        var frequency = new StackPanel();
        var copies = new StackPanel();
        Field(frequency, "Частота создания", BackupFrequency);
        Field(copies, "Хранить последних копий", BackupCopies);
        Grid.SetColumn(copies, 2);
        backupPolicy.Children.Add(frequency);
        backupPolicy.Children.Add(copies);
        backup.Children.Add(backupPolicy);
        var retentionHint = Hint("Старые копии автоматически удаляются. Это не влияет на историю версий автосохранения");
        backup.Children.Add(retentionHint);
        Button(backup, "Создать резервную копию", () => BackupRequested?.Invoke() ?? Task.CompletedTask);
        var graphs = Section(left, "Блок-схемы", verticalPadding: 8, titleBottomMargin: 6);
        ExtendedSceneBlockLimit.Margin = new Thickness(0, 3, 0, 3);
        graphs.Children.Add(ExtendedSceneBlockLimit);
        var glow = new Grid();
        glow.ColumnDefinitions.Add(new());
        glow.ColumnDefinitions.Add(new() { Width = new GridLength(12) });
        glow.ColumnDefinitions.Add(new());
        Field(glow, "Свечение вокруг блоков", BlockGlowInput, compact: true);
        Field(glow, "Сглаживание свечения", BlockGlowSmoothingInput, compact: true);
        Grid.SetColumn(glow.Children[1], 2);
        graphs.Children.Add(glow);
        const string gradientLabel = "Градиент для блоков шейдеров";
        var gradient = new DockPanel { Margin = new(0, 4, 0, 0) };
        DockPanel.SetDock(ShaderGradientInput, Dock.Right);
        ShaderGradientInput.MinWidth = 110;
        ShaderGradientInput.Width = 110;
        ShaderGradientInput.Margin = new Thickness();
        System.Windows.Automation.AutomationProperties.SetName(ShaderGradientInput, gradientLabel);
        gradient.Children.Add(ShaderGradientInput);
        gradient.Children.Add(new TextBlock
        {
            Text = gradientLabel, FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        });
        graphs.Children.Add(gradient);
        static Grid PairedChoices(ComboBox first, string firstLabel, ComboBox second, string secondLabel)
        {
            var choiceSettings = new Grid { Margin = new(0, 6, 0, 0) };
            choiceSettings.ColumnDefinitions.Add(new());
            choiceSettings.ColumnDefinitions.Add(new() { Width = new GridLength(12) });
            choiceSettings.ColumnDefinitions.Add(new());
            choiceSettings.RowDefinitions.Add(new() { Height = GridLength.Auto });
            choiceSettings.RowDefinitions.Add(new() { Height = GridLength.Auto });
            foreach (var (input, column, label) in new[]
            {
                (first, 0, firstLabel),
                (second, 2, secondLabel)
            })
            {
                // Share the label row so wrapped captions leave both controls aligned.
                var caption = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, 0, 3) };
                Grid.SetColumn(caption, column);
                choiceSettings.Children.Add(caption);
                input.MinWidth = 0;
                input.Margin = new Thickness();
                Grid.SetColumn(input, column);
                Grid.SetRow(input, 1);
                System.Windows.Automation.AutomationProperties.SetName(input, label);
                choiceSettings.Children.Add(input);
            }
            return choiceSettings;
        }
        graphs.Children.Add(PairedChoices(ChoiceBadgeInput, "Ярлыки для выборов ответа",
            ChoiceExpandInput, "Иконка настроек для варианта ответа"));
        Button(graphs, "Очистить раздел «Недавнее»", () => ClearRecentBlocksRequested?.Invoke() ?? Task.CompletedTask);
        var backupCard = (Border)backup.Parent;
        var backupTitle = (TextBlock)backup.Children[0];
        var graphCard = (Border)graphs.Parent;
        SizeChanged += (_, args) =>
        {
            // Use less outer whitespace at the minimum window height while keeping the graph rows spaced.
            bool compact = args.NewSize.Height < 600;
            bool narrow = compact && args.NewSize.Width < 900;
            backupPolicy.ColumnDefinitions[0].Width = new GridLength(narrow ? 1.6 : 1.4, GridUnitType.Star);
            double padding = narrow ? 6 : compact ? 10 : 18;
            backupCard.Padding = new Thickness(18, padding, 18, padding);
            backupTitle.Margin = new Thickness(0, 0, 0, narrow ? 6 : compact ? 8 : 12);
            storageHint.Margin = retentionHint.Margin = new Thickness(0, 3, 0, narrow ? 2 : compact ? 4 : 7);
            graphCard.Padding = new Thickness(18, narrow ? 6 : 8, 18, narrow ? 6 : 8);
            graphCard.Margin = new Thickness(0, 0, 0, compact ? 0 : 12);
        };
        var autosave = Section(right, "Автосохранение"); Field(autosave, "Интервал автосохранения", AutosaveInterval); Field(autosave, "Максимум версий на проект", HistoryLimit); autosave.Children.Add(KeepHistory);
        Button(autosave, "Просмотреть историю", () => HistoryRequested?.Invoke() ?? Task.CompletedTask);
        var keys = Section(right, "Горячие клавиши"); Button(keys, "Настроить горячие клавиши", () =>
        {
            var window = new HotkeySettingsWindow(Hotkeys) { Owner = Window.GetWindow(this) };
            EditorTheme.Apply(window, ThemeProvider?.Invoke() ?? "kne"); if (window.ShowDialog() == true) Hotkeys = window.Profile; return Task.CompletedTask;
        });
        var startup = Section(behaviorLeft, "Поведение при запуске"); Field(startup, "При запуске KNE…", Startup);
        projectRow = PathRow(StartupProject, "Выбрать проект…", () => BrowseFolder(StartupProject)); startup.Children.Add(projectRow);
        startup.Children.Add(Hint("Если выбран проект, но он был удалён или перемещён, KNE откроет главный экран и покажет предупреждение"));
        startup.Children.Add(AllowMultipleInstances);
        startup.Children.Add(PairedChoices(PlayerShell, "Игровая оболочка", PlayerApi, "Графический API Lidara.UI"));
        PlayerShell.ToolTip = "В этой сборке доступен только WPF. Выбор Lidara.UI включает проверку совместимости проекта.";
        PlayerApi.ToolTip = "Для Lidara.UI автоматический режим допускает возврат на WPF. Явный API требует его доступности.";
        var notifications = Section(behaviorRight, "Уведомления"); notifications.Children.Add(SoundEnabled); Field(notifications, "Звук уведомления", Sound);
        soundRow = PathRow(SoundFile, "Выбрать WAV…", () => { var dialog = new OpenFileDialog { Filter = "Звук WAV (*.wav)|*.wav" }; if (dialog.ShowDialog(Window.GetWindow(this)) == true) SoundFile.Text = dialog.FileName; }); notifications.Children.Add(soundRow);
        notifications.Children.Add(Toasts); notifications.Children.Add(Aggregate); notifications.Children.Add(new TextBlock { Text = "Когда показывать уведомления", FontWeight = FontWeights.SemiBold, Margin = new(0, 10, 0, 3) }); notifications.Children.Add(Minimized); notifications.Children.Add(Tips);
        notifications.Children.Add(Hint("После закрытия KNE работа завершается; новые уведомления не отправляются."));
        Button(notifications, "Проверить уведомления", () => TestNotificationRequested?.Invoke() ?? Task.CompletedTask);
        notifications.Children.Add(Hint("Уведомления используют Windows Action Center. Убедитесь, что KNE разрешён в параметрах уведомлений Windows"));
        var breaks = Section(behaviorLeft, "Ограничение по времени"); breaks.Children.Add(Breaks); Field(breaks, "Интервал напоминания", BreakInterval); Field(breaks, "Тип напоминания", BreakType);
        breaks.Children.Add(Hint("Мягкое напоминание предлагает взять перерыв для вашего здоровья и использует настройки некритичных уведомлений."));
        Field(breaks, "Длительность строгого перерыва", BreakDuration); breaks.Children.Add(WorkTime);
        Button(breaks, "Сбросить статистику", () => { ResetWorkRequested?.Invoke(); return Task.CompletedTask; }); right.Children.Add(Status);
        BehaviorStatus.SetBinding(TextBlock.TextProperty, new Binding(nameof(TextBlock.Text)) { Source = Status }); behaviorRight.Children.Add(BehaviorStatus);
        Startup.SelectionChanged += (_, _) => Refresh(); Sound.SelectionChanged += (_, _) => Refresh(); SoundEnabled.Click += (_, _) => Refresh(); Breaks.Click += (_, _) => Refresh(); BreakType.SelectionChanged += (_, _) => Refresh();
        Load(new(), [], "");
    }

    internal void Load(EditorPreferences value, Dictionary<string, string> keys, string defaultBackup)
    {
        BackupPath.Text = value.BackupPath == "" ? defaultBackup : value.BackupPath; BackupFrequency.SelectedValue = value.BackupMinutes; BackupCopies.SelectedValue = value.BackupCopies;
        ExtendedSceneBlockLimit.IsChecked = value.ExtendedSceneBlockLimit;
        BlockGlowInput.SelectedValue = value.GlowMode;
        BlockGlowSmoothingInput.SelectedValue = value.SmoothBlockGlow;
        ShaderGradientInput.SelectedValue = value.DynamicShaderGradient;
        ChoiceBadgeInput.SelectedValue = value.NumberChoiceBadges;
        ChoiceExpandInput.SelectedValue = value.ChoiceChevron;
        AutosaveInterval.SelectedValue = value.AutosaveMinutes; HistoryLimit.SelectedValue = value.AutosaveVersions; KeepHistory.IsChecked = value.KeepHistory;
        Startup.SelectedValue = value.Startup; StartupProject.Text = value.StartupProject; SoundEnabled.IsChecked = value.NotificationSound; Sound.SelectedValue = value.Sound; SoundFile.Text = value.SoundFile;
        AllowMultipleInstances.IsChecked = value.AllowMultipleInstances;
        PlayerShell.SelectedValue = value.PlayerShell ?? "wpf";
        PlayerApi.SelectedValue = value.PlayerApi ?? "auto";
        Toasts.IsChecked = value.Toasts; Aggregate.IsChecked = value.AggregateNotifications; Minimized.IsChecked = value.NotifyMinimized; Tips.IsChecked = value.NotifyTips;
        Breaks.IsChecked = value.BreakReminders; BreakInterval.SelectedValue = value.BreakMinutes; BreakType.SelectedValue = value.StrictBreak ? "strict" : "soft"; BreakDuration.SelectedValue = value.BreakDuration; WorkTime.IsChecked = value.ShowWorkTime;
        Hotkeys = new(keys); Status.Text = ""; Refresh();
    }
    internal EditorPreferences Value => new()
    {
        BackupPath = BackupPath.Text.Trim(), BackupMinutes = (int?)BackupFrequency.SelectedValue ?? -1, BackupCopies = (int?)BackupCopies.SelectedValue ?? 5,
        ExtendedSceneBlockLimit = ExtendedSceneBlockLimit.IsChecked == true,
        BlockGlow = (BlockGlowInput.SelectedValue is BlockGlowMode mode ? mode : BlockGlowMode.Medium).ToString(),
        SmoothBlockGlow = BlockGlowSmoothingInput.SelectedValue is not false,
        DynamicShaderGradient = ShaderGradientInput.SelectedValue is not false,
        NumberChoiceBadges = ChoiceBadgeInput.SelectedValue is true,
        ChoiceChevron = ChoiceExpandInput.SelectedValue is true,
        AutosaveMinutes = (int?)AutosaveInterval.SelectedValue ?? 5, AutosaveVersions = (int?)HistoryLimit.SelectedValue ?? 25, KeepHistory = KeepHistory.IsChecked == true,
        Startup = (string?)Startup.SelectedValue ?? "home", StartupProject = StartupProject.Text.Trim(), NotificationSound = SoundEnabled.IsChecked == true, Sound = (string?)Sound.SelectedValue ?? "standard", SoundFile = SoundFile.Text,
        AllowMultipleInstances = AllowMultipleInstances.IsChecked == true,
        PlayerShell = (string?)PlayerShell.SelectedValue,
        PlayerApi = (string?)PlayerApi.SelectedValue,
        Toasts = Toasts.IsChecked == true, AggregateNotifications = Aggregate.IsChecked == true, NotifyMinimized = Minimized.IsChecked == true, NotifyTips = Tips.IsChecked == true,
        BreakReminders = Breaks.IsChecked == true, BreakMinutes = (int?)BreakInterval.SelectedValue ?? 60, StrictBreak = (string?)BreakType.SelectedValue == "strict", BreakDuration = (int?)BreakDuration.SelectedValue ?? 5, ShowWorkTime = WorkTime.IsChecked == true
    };
    private void Refresh()
    {
        if (projectRow == null || soundRow == null) return;
        projectRow.IsEnabled = (string?)Startup.SelectedValue is "project" or "new_scene";
        Sound.IsEnabled = SoundEnabled.IsChecked == true; soundRow.IsEnabled = SoundEnabled.IsChecked == true && (string?)Sound.SelectedValue == "custom";
        BreakInterval.IsEnabled = BreakType.IsEnabled = Breaks.IsChecked == true; BreakDuration.IsEnabled = Breaks.IsChecked == true && (string?)BreakType.SelectedValue == "strict";
    }
    private void BrowseFolder(TextBox input) { var dialog = new OpenFolderDialog(); if (dialog.ShowDialog(Window.GetWindow(this)) == true) input.Text = dialog.FolderName; }
    private static ComboBox Choice(IEnumerable<(int Value, string Label)> values) => GraphicsSettingsEditor.Choice(values.Select(value => new GraphicsOption<int>(value.Value, value.Label)).ToArray());
    private static CheckBox Check(string label) => new() { Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap }, Margin = new(0, 5, 0, 5), VerticalContentAlignment = VerticalAlignment.Center };
    private static Panel Section(Panel parent, string title, double verticalPadding = 18, double titleBottomMargin = 12)
    {
        var panel = new DistributedSettingsPanel();
        panel.Children.Add(new TextBlock { Text = title, FontSize = 21, FontWeight = FontWeights.SemiBold, Margin = new(0, 0, 0, titleBottomMargin) });
        var border = new Border
        {
            Child = panel, Padding = new(18, verticalPadding, 18, verticalPadding), BorderThickness = new(1),
            CornerRadius = new(10), Margin = new(0, 0, 0, 12)
        };
        border.SetResourceReference(BackgroundProperty, "Editor.Surface");
        border.SetResourceReference(Border.BorderBrushProperty, "Editor.Border");
        parent.Children.Add(border);
        return panel;
    }
    private static (Grid Grid, UniformSettingsColumn Left, UniformSettingsColumn Right) Columns()
    {
        var grid = new Grid { MaxWidth = 1300, HorizontalAlignment = HorizontalAlignment.Center }; grid.ColumnDefinitions.Add(new()); grid.ColumnDefinitions.Add(new() { Width = new GridLength(18) }); grid.ColumnDefinitions.Add(new());
        var left = new UniformSettingsColumn(); var right = new UniformSettingsColumn(); Grid.SetColumn(right, 2); grid.Children.Add(left); grid.Children.Add(right); return (grid, left, right);
    }
    private static void Field(Panel panel, string label, FrameworkElement input, bool compact = false)
    {
        var field = new StackPanel();
        field.Children.Add(new TextBlock { Text = label, Margin = compact ? new(0, 0, 0, 3) : new(0, 4, 0, 5) });
        input.Margin = compact ? new Thickness() : new Thickness(0, 0, 0, 5);
        field.Children.Add(input);
        panel.Children.Add(field);
    }
    private static TextBlock Hint(string text) { var hint = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new(0, 3, 0, 7) }; hint.SetResourceReference(TextBlock.ForegroundProperty, "Editor.Muted"); return hint; }
    private static DockPanel PathRow(TextBox input, string title, Action browse)
    {
        var panel = new DockPanel(); var button = new Button { Content = title, Padding = new(10, 6, 10, 6), Margin = new(8, 0, 0, 0) }; button.Click += (_, _) => browse(); DockPanel.SetDock(button, Dock.Right); panel.Children.Add(button); input.Padding = new(6); panel.Children.Add(input); return panel;
    }
    private void Button(Panel panel, string title, Func<Task> action)
    {
        var button = new Button { Content = title, Padding = new(12, 6, 12, 6), Margin = new(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += async (_, _) => { button.IsEnabled = false; try { await action(); } catch (Exception error) { Status.Text = error.Message; } finally { button.IsEnabled = true; } }; panel.Children.Add(button);
    }
}
