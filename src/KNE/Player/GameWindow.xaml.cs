// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace KNE;

public partial class GameWindow : Window
{
    private readonly PlayerSessions sessions;
    private GameSessionOwner activeSession;
    private IGameSession runtime;
    private readonly ProjectInfo project;
    private GameSaveStore saves;
    private readonly DispatcherTimer renderTimer;
    private readonly LogBuffer pendingOutput = new();
    private readonly Queue<string> lines = new();
    private CancellationTokenSource? execution;
    private bool ready;
    private bool closed;
    private int textLength;
    private RuntimeWindowSettings? renderedSettings;
    private (int Width, int Height) appliedStoryWindowSize;
    private StoryFrame? renderedStory;
    private ChoicePresentation? choicePresentation;
    private SceneVisuals? renderedVisuals;
    private bool loaded;
    private readonly TaskCompletionSource presented = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool preparingBeforeOpen;
    private GameSessionOwner? preparedSession;
    internal IGameSession? PreparedSession => preparedSession?.Session;
    private int preparedTextSpeed;
    private bool startupFailed;
    private bool fullscreen;
    private WindowState previousWindowState;
    private double sceneViewportScale = 1;
    private DateTime noticeUntil;
    private readonly bool preview;
    private readonly bool deferOpeningBackground;
    private readonly RuntimeStartupLog? startupLog;
    internal StartupTrace? OpeningTrace => startupLog?.Trace;

    private double SceneRasterScale => sceneViewportScale * VisualTreeHelper.GetDpi(GameStage).DpiScaleX;

    public GameWindow(ProjectInfo project, GameSaveStore? saves = null, bool preview = false) : this(project, saves, preview, false) { }

    internal GameWindow(ProjectInfo project, GameSaveStore? saves, bool preview, bool deferOpeningBackground)
        : this(project, saves, preview, deferOpeningBackground, PlayerComposition.CreateSessions()) { }

    internal GameWindow(ProjectInfo project, GameSaveStore? saves, bool preview, bool deferOpeningBackground, PlayerSessions sessions)
    {
        this.sessions = sessions;
        startupLog = RuntimeStartupLog.Start(project, StandalonePlayer.RuntimeManifest, preview);
        using var windowStage = startupLog?.Stage("WPF · создание окна");
        using (windowStage?.Children.Stage("Чтение XAML и построение элементов"))
            InitializeComponent();
        InlineTextPresentation.SetLinkHandler(this, OpenInlineLinkAsync);
        PlayerInput.Answer.Padding = PlayerInput.Password.Padding = new Thickness(10, 4, 10, 4);
        PlayerInput.SubmitButton.Margin = new Thickness(0, 8, 8, 0);
        PlayerInput.CancelButton.Margin = new Thickness(0, 8, 0, 0);
        this.project = project;
        this.preview = preview;
        this.deferOpeningBackground = deferOpeningBackground;
        rollback = new(project.Engine.Game.RollbackDepth);
        this.saves = saves ?? new GameSaveStore(project.Path);
        using (windowStage?.Children.Stage("Диск · локальные настройки игрока"))
            LoadPreferences();
        Title = translations.Translate(GameTextCategory.MainMenu, project.Title);
        using (windowStage?.Children.Stage("WIC · иконка проекта"))
            Icon = ProjectIcon.Load(project.Path, project.Configuration.Metadata?.Icon);
        InitializePerformance();
        using (var theme = windowStage?.Children.Stage("Применение темы проекта"))
            ApplyEngineTheme(theme?.Children, loadBackground: !deferOpeningBackground);
        activeSession = CreateGameSession(blockFlowLifetime.Token);
        runtime = activeSession.Session;
        Activated += (_, _) => UpdatePlayClock();
        Deactivated += (_, _) => UpdatePlayClock();
        StateChanged += (_, _) => UpdatePlayClock();
        sceneEffects = new(VisualLayer, BackgroundImage, CharacterImage, SceneFlash, SceneTitle);
        using (windowStage?.Children.Stage("Подключение вывода шейдеров")) InitializeShaders();
        InitializeStoryControls();
        InitializeTriggerInput();
        InitializeProjectEvents();
        ContentRendered += (_, _) => initialViewportSize ??= ((FrameworkElement)Content).RenderSize;
        renderTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background,
            PlayerClock_Tick, Dispatcher);
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (loaded) return;
        loaded = true;
        try { await FinishOpeningAsync(); }
        finally { presented.TrySetResult(); }
    }

    private async Task FinishOpeningAsync()
    {
        if (startupFailed) return;
        RecordProjectActivity();
        if (diagnosticConsole) SetConsoleVisible(true, focus: false);
        UpdatePerformance();
        bool openedWhilePreparing = StartupSplash.Visibility == Visibility.Visible;
        if (!openedWhilePreparing)
        {
            try { PreparePresentation(); }
            catch (Exception error) { ShowStartupError(error, "Загрузка UI плагинов"); return; }
        }
        if (project.Engine.Window.Mode == "maximized") WindowState = WindowState.Maximized;
        if (fullscreen != (preferences.Fullscreen ?? project.Engine.Window.Mode == "fullscreen")) ToggleFullscreen();
        ApplyInitialClientSize();
        if (IsLoaded)
        {
            StartupViewportBackground.Visibility = Visibility.Visible;
            UpdateStartupBackgroundBounds(((FrameworkElement)Content).RenderSize);
        }
        bool useMenu = UsesMainMenu;
        bool hasPrelude = useMenu && !string.IsNullOrWhiteSpace(project.Configuration.EntryPoints?.PreMenuScene);
        try
        {
            MenuOverlay.IsEnabled = false;
            if (useMenu) ContinueButton.IsEnabled = false;
            Func<Task> splash = () => PlayStartupSplashAsync(blockFlowLifetime.Token);
            await Task.WhenAll(startupLog?.MeasureAsync("Стартовая заставка", splash) ?? splash(),
                openingPreparation ??= PrepareOpeningAsync(blockFlowLifetime.Token));
            if (!closed) PreparePresentation();
        }
        catch (OperationCanceledException) when (closed) { return; }
        catch (Exception ex)
        {
            if (!startupFailed) ShowStartupError(ex, "Инициализация проекта");
            return;
        }
        finally { StartupSplash.Visibility = Visibility.Collapsed; }
        if (closed) return;
        using (startupLog?.Stage(hasPrelude ? "Подготовка сцены до меню" : useMenu ? "Показ главного меню" : "Запуск первой сцены"))
        {
            RenderConsole();
            MenuOverlay.IsEnabled = true;
            if (hasPrelude) await StartPreMenuAsync();
            else if (useMenu && execution == null && !ready) ShowMenu();
            if (!useMenu)
            {
                await StartGameAsync();
                if (!closed && startupStorageNotice is { } storageNotice) Notify(storageNotice);
            }
        }
        if (!closed && !startupFailed && startupLog is { } log)
        {
            log.RecordUsedStack(GraphicsEnvironment.For(this).RendererDescription, audioPlayers.Values.Any(player => player.Source != null),
                shaders?.ActiveProgramPaths.Any() == true, ((preparedSession?.Session ?? runtime) as ProcessGameSession)?.WorkerWorkingSet);
            log.Finish("Готово");
        }
    }

    private bool UsesMainMenu => project.Engine.Game.MainMenu && !preview && project.Engine.Screens.Find("main_menu") != null;
    private Task? openingPreparation;
    private bool presentationPrepared;

    private void PreparePresentation()
    {
        if (presentationPrepared) return;
        using var stage = startupLog?.Stage("Подготовка интерфейса");
        using (var plugins = stage?.Children.Stage("Загрузка UI-плагинов"))
            InitializePlayerPlugins(plugins?.Children);
        if (playerPlugins?.InitializedPlugin == true)
        {
            // The constructor already applied the theme. Only a plugin can
            // have changed it before the first screen.
            using var theme = stage?.Children.Stage("Применение темы после загрузки плагинов");
            ApplyEngineTheme(theme?.Children);
        }
        presentationPrepared = true;
    }

    internal async Task ShowPreparedAsync(CancellationToken token = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, blockFlowLifetime.Token);
        preparingBeforeOpen = true;
        try
        {
            var preparation = openingPreparation ??= PrepareOpeningAsync(lifetime.Token);
            if (!preview && !IsVisible)
            {
                await Task.WhenAny(preparation, Task.Delay(TimeSpan.FromSeconds(2), lifetime.Token));
                lifetime.Token.ThrowIfCancellationRequested();
                if (!preparation.IsCompleted && !closed)
                {
                    MenuOverlay.Visibility = Visibility.Collapsed;
                    StartupSplash.Visibility = Visibility.Visible;
                    Show();
                }
            }
            await preparation;
            lifetime.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            if (!closed) { exitApproved = true; Close(); }
            return;
        }
        catch (Exception error)
        {
            if (!closed && !IsVisible)
            {
                if (!startupFailed) ShowStartupError(error, "Инициализация проекта");
                Show();
            }
            return;
        }
        finally { preparingBeforeOpen = false; }
        if (!IsVisible && !closed) Show();
        if (!closed) await presented.Task;
    }

    private async Task PrepareOpeningAsync(CancellationToken token, bool initializeServices = true)
    {
        // Publish the shared task before running initialization callbacks on the dispatcher.
        await Dispatcher.Yield();
        await PrepareNextGameAsync(token, initializeServices);
    }

    private async Task PrepareNextGameAsync(CancellationToken token, bool initializeServices = false)
    {
        var log = initializeServices ? startupLog : null;
        var owner = CreateGameSession(token, log);
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            await owner.RunAsync(Prepare, token);
            token.ThrowIfCancellationRequested();
            if (closed) throw new OperationCanceledException(blockFlowLifetime.Token);
        }
        catch { await owner.DisposeAsync(); throw; }
        var obsolete = preparedSession;
        preparedSession = owner;
        if (obsolete != null) await obsolete.DisposeAsync();
        if (diagnosticConsole)
            QueueOutput($"Подготовка проекта: {System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalSeconds:F2} с.");

        async Task Prepare(CancellationToken token)
        {
            var candidate = (ISessionOpening)owner.Session;
            ProjectOpening opening;
            using (log?.Stage("Запуск Lua-worker и чтение точек входа"))
                opening = await candidate.InspectOpeningAsync(token);
            log?.Checkpoint();
            if (initializeServices)
                using (var services = log?.Stage("Инициализация системных служб и разрешений"))
                    await (systemInitialization = InitializeSystemServicesAsync(opening.UsesFiles, token, services?.Children));
            int speed = preferences.TextSpeed;
            candidate.ConfigureDialogue(speed, preferences.Language);
            Func<Task> prepare = () => candidate.PrepareOpeningAsync(token);
            async Task Preload()
            {
                var background = await assets.PreloadOpeningAsync(project, UsesMainMenu, token);
                if (!closed && initializeServices && deferOpeningBackground) DefaultBackgroundImage.Source = background;
            }
            await Task.WhenAll(log?.MeasureAsync("Инициализация Lua и подготовка сценариев", prepare) ?? prepare(),
                log?.MeasureAsync("Диск / WIC · предзагрузка стартовых ресурсов", Preload) ?? Preload());
            log?.Checkpoint();
            token.ThrowIfCancellationRequested();
            preparedTextSpeed = speed;
        }
    }

    private void ApplyEngineTheme(StartupTrace? trace = null, bool loadBackground = true)
    {
        var settings = project.Engine;
        var theme = settings.Theme;
        if (vmInitialArea == null)
        {
            Width = settings.Window.Width; Height = settings.Window.Height;
            WindowStartupLocation = settings.Window.Position == "center" ? WindowStartupLocation.CenterScreen : WindowStartupLocation.Manual;
        }
        ResizeMode = settings.Window.Resizable ? ResizeMode.CanResize : ResizeMode.NoResize;
        if (vmInitialArea == null && settings.Window.Position == "manual")
        {
            Left = Math.Clamp(settings.Window.Left, SystemParameters.VirtualScreenLeft,
                Math.Max(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width));
            Top = Math.Clamp(settings.Window.Top, SystemParameters.VirtualScreenTop,
                Math.Max(SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Height));
        }
        using (trace?.Stage("WPF · настройка шрифтов"))
            FontFamily = new FontFamily(theme.FontFamily);
        Resources["GameTextBrush"] = Brush(theme.TextColor);
        Resources["GameAccentBrush"] = Brush(theme.AccentColor);
        Resources["GameBackgroundBrush"] = Brush(theme.BackgroundColor);
        Resources["GameButtonBrush"] = Brush(theme.ButtonColor);
        Background = Brush(theme.BackgroundColor);
        DefaultBackground.Background = EnginePresentation.CreateBackground(theme);
        ConfigureDefaultBackdrop();
        if (theme.BackgroundImage == null) DefaultBackgroundImage.Source = null;
        else if (loadBackground)
        {
            using var background = trace?.Stage("Диск / WIC · фоновое изображение темы");
            DefaultBackgroundImage.Source = LoadImage(ResourcePaths.Resolve(project.Path, theme.BackgroundImage));
        }
        UpdateDefaultBackdropVisibility(true);
        EnginePresentation.ApplyDialogueTheme(theme, new(GameStage.Width, GameStage.Height), DialoguePanel, SpeakerText, DialogueText);
        CharacterImage.Width = theme.CharacterWidth;
        MenuTitle.Text = translations.Translate(GameTextCategory.MainMenu, project.Title);
        MenuSubtitle.Text = translations.Translate(GameTextCategory.MainMenu, settings.Game.Subtitle);
        MenuPanel.Width = theme.Menu.Width;
        MenuTitle.FontSize = theme.Menu.TitleFontSize;
        MenuSubtitle.FontSize = theme.Menu.SubtitleFontSize;
        MenuOverlay.Background = Brush(theme.Menu.OverlayColor);
        SaveBrowserPanel.Background = Brush(theme.Dialogue.BackgroundColor);
        MenuScroll.HorizontalAlignment = theme.Menu.Alignment switch
        {
            "left" => HorizontalAlignment.Left, "right" => HorizontalAlignment.Right, _ => HorizontalAlignment.Center
        };
        StartButton.Content = translations.Translate(GameTextCategory.MainMenu, settings.Game.StartLabel);
        ContinueButton.Content = translations.Translate(GameTextCategory.MainMenu, settings.Game.ContinueLabel);
        ExitButton.Content = translations.Translate(GameTextCategory.MainMenu, settings.Game.ExitLabel);
        MenuOverlay.Visibility = settings.Game.MainMenu && !preview &&
            string.IsNullOrWhiteSpace(project.Configuration.EntryPoints?.PreMenuScene) ? Visibility.Visible : Visibility.Collapsed;
        renderedSettings = settings.RuntimeDefaults(project.Title);
        appliedStoryWindowSize = (settings.Window.Width, settings.Window.Height);
    }

    private static SolidColorBrush Brush(string color) => new((Color)ColorConverter.ConvertFromString(color));

    private void ShowStartupError(Exception error, string operation = "Выполнение сценария")
    {
        startupLog?.Finish("Запуск завершился ошибкой: " + operation);
        pluginOverlay.Visibility = Visibility.Collapsed;
        startupFailed = true;
        ready = false;
        ScriptHud.Visibility = Visibility.Collapsed;
        RefreshRenderingSubscription();
        activeScreen = null;
        screenHistory.Clear();
        screenButtons.Clear();
        ScreenCanvas.Children.Clear();
        SceneArea.Visibility = Visibility.Collapsed;
        MenuOverlay.Visibility = Visibility.Collapsed;
        GameControls.Visibility = Visibility.Collapsed;
        SetConsoleVisible(diagnosticConsole, focus: false);
        NoticePanel.Visibility = Visibility.Collapsed;
        MenuOverlay.IsEnabled = false;
        GameControls.IsEnabled = false;
        AutoDialogueButton.IsEnabled = false;
        CommandInput.IsEnabled = false;
        CommandInput.Visibility = Visibility.Collapsed;
        RollbackButton.IsEnabled = HistoryButton.IsEnabled = false;
        ChoicePanel.IsEnabled = false;
        StopButton.IsEnabled = false;
        StartButton.IsEnabled = false;
        ContinueButton.IsEnabled = false;
        ResumeButton.IsEnabled = false;
        PauseButton.IsEnabled = false;
        SaveButton.IsEnabled = false;
        LoadButton.IsEnabled = false;
        SaveSelectedButton.IsEnabled = false;
        LoadSelectedButton.IsEnabled = false;
        DeleteSelectedButton.IsEnabled = false;
        AnimatedBackdrop.Configure(project.Engine.Theme, false);
        renderTimer.Stop();
        DialogueEffects.Stop();
        choicePresentation?.Stop();
        CloseAudio();
        sceneEffects?.Stop();
        currentErrorReport = GameErrorReport.Create(project, error, operation);
        if (project.Engine.Security.CrashReports) _ = PersistCrashReportAsync(currentErrorReport);
        StartupErrorMessage.Text = currentErrorReport.ToDisplayText();
        terminal?.Write(StartupErrorMessage.Text);
        ErrorActionStatus.Text = "";
        RefreshErrorActions();
        RenderConsole();
        if (HasProjectEvent("error")) _ = PresentProjectErrorAsync(currentErrorReport);
        else ShowProjectErrorOverlay();
    }

    private void SceneViewport_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        double scale = Math.Min(e.NewSize.Width / GameStage.Width, e.NewSize.Height / GameStage.Height);
        if (scale <= 0 || scale == sceneViewportScale) return;
        sceneViewportScale = scale;
        AnimatedBackdrop.SetViewportScale(scale);
    }

    private async Task StartGameAsync()
    {
        await ExecuteAsync(async () =>
        {
            if (openingPreparation != null) await openingPreparation.WaitAsync(execution!.Token);
            // An explicit settings change must be visible to init and reproducible
            // when loading a save, so only reuse a worker with matching input settings.
            if (preparedSession is { } obsolete && preparedTextSpeed != preferences.TextSpeed)
            {
                preparedSession = null;
                await obsolete.DisposeAsync();
            }
            var candidate = preparedSession ?? CreateGameSession(execution!.Token);
            preparedSession = null;
            if (candidate.Session is ProcessGameSession worker) worker.PresentationLanguage = preferences.Language;
            double previousPlayTime = ReadPlayTime();
            ResetPlayTime();
            try { await candidate.RunAsync(candidate.Session.StartAsync, execution!.Token); }
            catch
            {
                ResetPlayTime(previousPlayTime);
                await candidate.DisposeAsync();
                throw;
            }
            await ReplaceSessionAsync(candidate);
        }, starting: true, operation: "Запуск игры", showProgress: openingPreparation is { IsCompleted: false },
            startTransition: MenuOverlay.Visibility == Visibility.Visible ? project.Engine.Game.StoryStartTransition : null);
    }

    private async Task ReplaceSessionAsync(GameSessionOwner candidate)
    {
        if (closed) { await candidate.DisposeAsync(); return; }
        try { await activeSession.DisposeAsync(); }
        catch { await candidate.DisposeAsync(); throw; }
        if (closed) { await candidate.DisposeAsync(); return; }
        ActivateSession(candidate);
        sceneSaves.Reset();
        rollback.Clear(); autosave.Reset(); ResetStoryControls();
        ResetTriggerInput();
        gameplayUi?.Reset();
        DialogueEffects.Reset();
        StopDialogueReveal();
        choicePresentation?.Reset();
        clockSuspended = false;
        lastSceneTick = System.Diagnostics.Stopwatch.GetTimestamp();
        ready = true;
        renderedStory = null; renderedSettings = null; renderedVisuals = null;
        CloseAudio();
        sceneEffects?.Stop();
        ShowGameplay();
    }

    private async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        if (startupFailed || execution != null) return;
        if (ready && !await ConfirmInGameAsync("Новая игра",
            "Начать новую игру? Несохранённый прогресс будет потерян. Существующие сохранения останутся доступны.")) return;
        await StartGameAsync();
    }

    private async void ContinueButton_Click(object sender, RoutedEventArgs e)
    {
        // Continue uses the most recent automatically recorded progress, with the manual slot as fallback.
        await LoadGameAsync(saves.Exists("auto") ? "auto" : "quick");
    }

    private async void PauseButton_Click(object sender, RoutedEventArgs e) { if (await TryButtonTriggerAsync(sender)) return; if (execution == null && ready && !preMenuActive) ShowMenu(); }
    private void ResumeButton_Click(object sender, RoutedEventArgs e) { if (execution == null && ready) ShowGameplay(); }
    private void ExitButton_Click(object sender, RoutedEventArgs e) => Close();

    private void ShowMenu()
    {
        advancedTriggers.Reset();
        if (startupFailed) return;
        ScriptHud.Visibility = Visibility.Collapsed;
        screenHistory.Clear();
        var layout = project.Engine.Screens.Find(ready ? "pause" : "main_menu");
        if (layout == null)
        {
            if (ready) { ShowGameplay(); return; }
            Notify("Главное меню отключено."); return;
        }
        SuspendScenePresentation();
        ShowLayout(layout.Id);
        MenuOverlay.Visibility = Visibility.Visible;
        UpdatePlayClock();
        ResumeButton.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        DialoguePanel.Visibility = Visibility.Collapsed;
        GameControls.Visibility = Visibility.Collapsed;
        if (!diagnosticConsole) SetConsoleVisible(false, focus: false);
        PauseAudio();
        StartMenuMusic();
        DialogueEffects.Stop();
        choicePresentation?.Stop();
        ContinueButton.IsEnabled = saves.Exists("auto") || saves.Exists("quick");
        if (ready) ResumeButton.Focus(); else StartButton.Focus();
        RunMainMenuEvent();
    }

    private void ShowGameplay()
    {
        if (startupFailed) return;
        bool restore = ResumeScenePresentation();
        ClearHistoryScreen();
        lastSceneTick = System.Diagnostics.Stopwatch.GetTimestamp();
        clockSuspended = false;
        activeScreen = null; screenHistory.Clear();
        MenuOverlay.Visibility = Visibility.Collapsed;
        UpdatePlayClock();
        DialoguePanel.Visibility = Visibility.Visible;
        GameControls.Visibility = Visibility.Visible;
        StopMenuMusic();
        ResumeAudio();
        DialoguePanel.Focus();
        if (restore && execution == null) RenderOutput();
    }

    private void ToggleFullscreen()
    {
        if (!fullscreen)
        {
            previousWindowState = WindowState;
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = project.Engine.Window.Resizable ? ResizeMode.CanResize : ResizeMode.NoResize;
            WindowState = previousWindowState;
        }
        fullscreen = !fullscreen;
        preferences.Fullscreen = fullscreen; preferencesDirty = true;
    }

    private void Notify(string text)
    {
        if (startupFailed) return;
        NoticeText.Text = translations.Translate(GameTextCategory.Notifications, text);
        NoticePanel.Visibility = Visibility.Visible;
        noticeUntil = DateTime.UtcNow.AddSeconds(5);
    }

    private async Task ExecuteAsync(Func<Task> action, bool starting = false, string operation = "Выполнение сценария", bool playerAction = false,
        MenuTransitionSettings? startTransition = null, bool showProgress = false)
    {
        if (closed || startupFailed || returningToMenu || execution != null || pumpingSceneTime) return;
        clockSuspended = false;
        execution = new CancellationTokenSource();
        string? operationNotice = null;
        IDisposable? transitionCover = null;
        StopButton.IsEnabled = true;
        CommandInput.IsEnabled = false;
        RollbackButton.IsEnabled = HistoryButton.IsEnabled = false;
        ChoicePanel.IsEnabled = false;
        StartButton.IsEnabled = false; ContinueButton.IsEnabled = false; ResumeButton.IsEnabled = false;
        PauseButton.IsEnabled = false;
        if (starting && project.Engine.Game.ShowProjectLoadingNotice && preparedSession == null)
            Notify(GameTextCatalog.ProjectLoadingNotice);
        else if (showProgress && project.Engine.Performance.LoadingIndicator)
            Notify(operation + "…");
        StatusText.Text = starting ? "Загрузка сценария…" : "Выполнение команды…";
        try
        {
            var menuRoot = GameStage;
            var previousMenu = startTransition == null ? null : CaptureMenuTransition(startTransition);
            if (previousMenu != null) transitionCover = SceneTransitionPresenter.Hold(menuRoot, previousMenu);
            var previousScene = runtime.Visuals.Scene;
            var previousFrame = runtime.Story;
            string previousKind = previousFrame.Kind;
            GameCheckpoint? before = null;
            if (playerAction && ready && project.Engine.Game.RollbackDepth > 0 && (previousKind is "dialogue" or "choice"))
            {
                try { before = await CaptureRollbackPositionAsync(execution.Token); }
                catch (Exception error) when (GameErrorReport.TryGet(error) == null && error is InvalidOperationException or NotSupportedException or System.IO.InvalidDataException or System.Text.Json.JsonException)
                { operationNotice = "Откат для этого действия недоступен: " + error.Message; QueueOutput(operationNotice); }
            }
            await action();
            if (closed) return;
            if (!preview && !closed && runtime.Story is { EndAction: "menu" } menuEnd)
            {
                // Discard the old scene before image preparation, autosave or
                // a scene transition can delay the terminal menu action.
                transitionCover?.Dispose();
                transitionCover = null;
                NoticePanel.Visibility = Visibility.Collapsed;
                HandleSceneEnd(menuEnd);
                return;
            }
            await PrepareSceneImagesAsync(previousScene, execution.Token);
            var previousImage = previousMenu == null && NeedsSceneTransition(previousScene, starting)
                ? SceneTransitionPresenter.Capture(SceneArea, SceneRasterScale) : null;
            if (previousImage != null) transitionCover = SceneTransitionPresenter.Hold(SceneArea, previousImage);
            if (playerAction && !SameNarrativeStop(previousFrame, runtime.Story))
            {
                RememberReadDialogue(previousFrame);
                rollForward.Clear();
                if (before != null) rollback.Push(before);
            }
            if (closed) return;
            if (starting) ready = true;
            if (ready && !preMenuActive && SaveStorageWritable && SceneSavePolicy.AllowAuto(runtime.Visuals.Scene) &&
                (starting && project.Engine.Game.AutoSave && !saves.Exists("auto") ||
                 playerAction && previousFrame.Reveal == null && autosave.Completed(project.Engine.Game, previousKind)))
            {
                try { await StoreSaveAsync("auto", execution.Token); }
                catch (Exception ex) when (GameErrorReport.TryGet(ex) == null)
                { operationNotice = "Автосохранение не выполнено: " + ex.Message; QueueOutput(operationNotice); }
            }
            if (ready)
            {
                try { await SaveSceneEntryAsync(execution.Token); }
                catch (Exception error) when (GameErrorReport.TryGet(error) == null && error is not OperationCanceledException)
                { operationNotice = "Точка входа не сохранена: " + error.Message; QueueOutput(operationNotice); }
            }
            var currentScene = runtime.Visuals.Scene;
            transitionCover?.Dispose(); transitionCover = null;
            if (previousMenu != null)
            {
                PresentSceneOutput();
                if (!closed && !startupFailed) await SceneTransitionPresenter.PlayMenuAsync(menuRoot, previousMenu, startTransition!,
                    execution.Token, SceneRasterScale);
            }
            else if (previousImage != null && currentScene != null && SceneChanged(previousScene, starting))
            {
                PresentSceneOutput();
                if (!closed && !startupFailed) await SceneTransitionPresenter.PlayAsync(this, project, SceneArea, previousImage,
                    previousScene?.Settings.ExitTransition ?? new(), currentScene.Exited ? new() : currentScene.Settings.EntryTransition,
                    execution.Token, SceneRasterScale);
            }
            StatusText.Text = "Готово";
            if (operationNotice == null) NoticePanel.Visibility = Visibility.Collapsed; else Notify(operationNotice);
        }
        catch (OperationCanceledException)
        {
            QueueOutput("Выполнение остановлено.");
            StatusText.Text = "Остановлено";
            Notify("Выполнение остановлено.");
        }
        catch (Exception ex)
        {
            QueueOutput("Ошибка: " + ex.Message);
            StatusText.Text = "Ошибка выполнения";
            if (starting || GameErrorReport.TryGet(ex) != null) ShowStartupError(ex, operation);
            else Notify("Ошибка: " + ex.Message);
        }
        finally
        {
            transitionCover?.Dispose();
            execution.Dispose();
            execution = null;
            ScheduleTriggerDrain();
            if (!closed && !startupFailed)
            {
                StopButton.IsEnabled = false;
                CommandInput.IsEnabled = ready;
                RenderOutput();
                StartButton.IsEnabled = true; ResumeButton.IsEnabled = ready; PauseButton.IsEnabled = ready;
                if (DebugOverlay.Visibility == Visibility.Visible && ready && (detachedConsole == null || detachedConsole.IsActive)) CommandInput.Focus();
                else if (ready && MenuOverlay.Visibility != Visibility.Visible)
                {
                    if (runtime.Story.Kind == "choice") ChoicePanel.Children.OfType<Button>().FirstOrDefault(button => button.IsEnabled)?.Focus();
                    else if (runtime.Story.Kind != "input") DialoguePanel.Focus();
                }
            }
            else if (!closed) RefreshErrorActions();
        }
    }

    private async void CommandInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || execution != null || !ready || MenuOverlay.Visibility == Visibility.Visible) return;
        e.Handled = true;
        string command = CommandInput.Text.Trim();
        if (command.Length == 0) return;
        CommandInput.Clear();
        await RunConsoleCommandAsync(command);
    }

    private void StopButton_Click(object sender, RoutedEventArgs e) => StopExecution();

    private void StopExecution()
    {
        clockSuspended = true; clockTickOperation?.Cancel();
        execution?.Cancel();
        StopButton.IsEnabled = false;
        StatusText.Text = "Остановка…";
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (await TryButtonTriggerAsync(sender)) { e.Handled = true; return; }
        if (execution != null || !ready || !CanSaveInScene) return;
        bool saved = false;
        await ExecuteAsync(async () =>
        {
            await StoreSaveAsync("quick", execution!.Token);
            QueueOutput("Игра сохранена.");
            saved = true;
        }, operation: "Сохранение игры", showProgress: true);
        if (saved) Notify("Игра сохранена.");
    }

    private async void LoadButton_Click(object sender, RoutedEventArgs e)
    {
        if (await TryButtonTriggerAsync(sender)) { e.Handled = true; return; }
        await LoadGameAsync("quick");
    }

    private async Task LoadGameAsync(string slot)
    {
        if (execution != null || preMenuActive) return;
        await ExecuteAsync(async () =>
        {
            if (openingPreparation != null) await openingPreparation.WaitAsync(execution!.Token);
            var checkpoint = await saves.LoadAsync(slot, execution!.Token);
            var candidate = CreateGameSession(execution.Token);
            double previousPlayTime = ReadPlayTime();
            ResetPlayTime(checkpoint.PlayedSeconds);
            try { await candidate.RunAsync(token => candidate.Session.RestoreAsync(checkpoint, token), execution.Token); }
            catch
            {
                ResetPlayTime(previousPlayTime);
                await candidate.DisposeAsync();
                throw;
            }
            await ReplaceSessionAsync(candidate);
            if (closed) return;
            if (preparedSession is { } unused)
            {
                preparedSession = null;
                await unused.DisposeAsync();
            }
            sceneSaves.MarkRestored(runtime.Visuals.Scene);
            QueueOutput("Сохранение загружено.");
            rollback.Restore(checkpoint);
        }, operation: "Загрузка сохранения", showProgress: true);
    }

    internal bool CanContinueDialogue => ready && !closed && !startupFailed && !systemFrozen && videoPlayback == null &&
        execution == null && !pumpingSceneTime && !historyOpen && confirmation == null && MenuOverlay.Visibility != Visibility.Visible &&
        (dialogueHidden || runtime.Story.CanAdvance || HasButtonTrigger("next"));

    internal async Task ContinueDialogueAsync()
    {
        if (!CanContinueDialogue) return;
        if (dialogueHidden) { SetDialogueHidden(false); return; }
        if (await DispatchTriggerAsync(new("button", Button: "next"))) { rollForward.Clear(); return; }
        await ExecuteAsync(() => runtime.AdvanceAsync(execution!.Token), operation: "Продолжение сценария",
            playerAction: true);
    }

    private async void ChoiceButton_Click(object sender, RoutedEventArgs e)
    {
        if (await TryButtonTriggerAsync(sender)) { e.Handled = true; return; }
        if (sender is Button { Tag: int index } && execution == null && MenuOverlay.Visibility != Visibility.Visible)
            await ExecuteAsync(() => runtime.ChooseAsync(index, execution!.Token), operation: "Выбор ответа", playerAction: true);
        e.Handled = true;
    }

    private async void SceneArea_Continue(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        if (!CanContinueDialogue || runtime.Story.WaitForKey || GameTriggerInput.UsesOwnInput(source) ||
            source is Visual hit && (ReferenceEquals(hit, DialogueFooter) || DialogueFooter.IsAncestorOf(hit))) return;
        e.Handled = true;
        await ContinueDialogueAsync();
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (StartupSplash.Visibility == Visibility.Visible || returningToMenu) { e.Handled = true; return; }
        if (ConfirmationOverlay.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape) { CompleteConfirmation(false); e.Handled = true; }
            else if (e.Key is not (Key.Tab or Key.Enter or Key.Space)) e.Handled = true;
            return;
        }
        if (historyOpen)
        {
            if (e.Key == Key.Escape) { CloseHistory(); e.Handled = true; }
            else if (e.Key == Key.F11) { ToggleFullscreen(); e.Handled = true; }
            return;
        }
        if (systemFrozen) { HandleFrozenInput(e); return; }
        if (HandleVideoInput(e)) return;
        if ((!startupFailed || IsConsoleOpen) && TryToggleConsole(e)) return;
        if (ProcessPluginInput(new("key", (e.Key == Key.System ? e.SystemKey : e.Key).ToString()))) { e.Handled = true; return; }
        if (startupFailed)
        {
            if (e.Key is Key.F3 or Key.Escape or Key.Space or Key.F11 ||
                GameConsoleShortcut.Matches(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers, project.Engine.Performance.ConsoleHotkey))
                e.Handled = true;
            return;
        }
        if (!CommandInput.IsKeyboardFocusWithin) RecordScriptInput((e.Key == Key.System ? e.SystemKey : e.Key).ToString());
        if (runtime.Story.WaitForKey && CanContinueDialogue && !GameTriggerInput.UsesOwnInput(e.OriginalSource as DependencyObject))
        {
            e.Handled = true;
            if (!e.IsRepeat) await ContinueDialogueAsync();
            return;
        }
        if (!CommandInput.IsKeyboardFocusWithin && advancedTriggers.KeyDown(e)) { e.Handled = true; return; }
        var signal = triggerInput.KeyDown(e);
        if (signal != null && runtime.Story.Triggers.Any(trigger => trigger.Matches(signal)) && ready && execution == null)
        { e.Handled = true; await DispatchTriggerAsync(signal); return; }
        if (e.Key == Key.Back && !GameTriggerInput.IsEditing(e.OriginalSource as DependencyObject) && ready && MenuOverlay.Visibility != Visibility.Visible)
        { e.Handled = true; await RollbackAsync(); return; }
        if (e.Key == Key.F11) { ToggleFullscreen(); e.Handled = true; return; }
        if (await HandleStoryControlKeyAsync(e)) return;
        if (e.Key == Key.Escape && runtime.Story.Kind == "input" && MenuOverlay.Visibility != Visibility.Visible)
        { PlayerInput.CancelFromEscape(); e.Handled = true; return; }
        if (e.Key == Key.Escape && ready && execution == null && !preMenuActive)
        {
            if (MenuOverlay.Visibility == Visibility.Visible) ShowGameplay(); else ShowMenu();
            e.Handled = true; return;
        }
        if (e.Key is Key.Space or Key.Enter && Keyboard.Modifiers == ModifierKeys.None &&
            !GameTriggerInput.UsesOwnInput(e.OriginalSource as DependencyObject) && CanContinueDialogue)
        {
            e.Handled = true;
            if (!e.IsRepeat) await ContinueDialogueAsync();
        }
    }

    private Task? windowCleanup;
    // A successful constructor transfers the session root to Window_Closed.
    // A failed one has no Closed event, even if it already created a worker.
    internal static async ValueTask<GameWindow> CreateOwnedAsync(PlayerSessions sessions, Func<PlayerSessions, GameWindow> create)
    {
        try { return create(sessions); }
        catch
        {
            await sessions.DisposeAsync();
            throw;
        }
    }

    internal Task WhenReleased => windowCleanup ?? Task.CompletedTask;

    private async void Window_Closed(object? sender, EventArgs e)
    {
        presented.TrySetResult();
        startupLog?.Finish("Запуск прерван");
        DisposePlayerPlugins();
        CompleteConfirmation(false);
        closed = true; assets.Clear();
        SetConsoleVisible(false, focus: false);
        CompositionTarget.Rendering -= PerformanceRendering;
        gameplayUi?.Reset(); gameplayUi = null;
        ScriptScreenCanvas.Children.Clear(); MainScriptScreenCanvas.Children.Clear(); ScreenCanvas.Children.Clear();
        formattedSnapshot = default; formattedVariableBody = renderedVariables = null;
        BackgroundImage.Source = CharacterImage.Source = DefaultBackgroundImage.Source = null;
        blockFlowLifetime.Cancel();
        renderTimer.Stop();
        FlushPreferences();
        CloseAudio();
        sceneEffects?.Stop();
        execution?.Cancel();
        StopDialogueReveal();
        DialogueEffects.Stop();
        choicePresentation?.Stop();
        preparedSession = null;
        try { await (windowCleanup = ReleasePlayerAsync()); }
        catch (Exception ex) { System.Diagnostics.Trace.TraceError("Lua cleanup failed: {0}", ex); }
    }

    private async Task ReleasePlayerAsync()
    {
        // Start cancellation before yielding to the dispatcher. Project deletion
        // and Closed must both wait for the same cleanup, including candidates.
        var workers = sessions.DisposeAsync().AsTask();
        try { if (shaders != null) await shaders.DisposeAsync(); }
        finally { await workers; }
    }

    private void QueueOutput(string text)
    {
        pendingOutput.Enqueue(text);
    }

    private StoryFrame? lastPresentedStory;
    private SceneVisuals? lastPresentedVisuals;
    private RuntimeWindowSettings? lastPresentedWindow;

    private void RefreshPlayerStatus(bool refreshDiagnostics = true)
    {
        FlushPreferences();
        if (NoticePanel.Visibility == Visibility.Visible && execution == null && DateTime.UtcNow >= noticeUntil)
            NoticePanel.Visibility = Visibility.Collapsed;
        RenderConsole();
        if (refreshDiagnostics && !startupFailed) UpdatePerformanceOverlay(performanceScene, performanceFunction, lastPresentedObjectCount);
    }

    private void RenderOutput()
    {
        if (closed || startupFailed || systemFrozen) return;
        if ((execution != null || pumpingSceneTime) && !presentDuringOperation) { RenderConsole(); return; }
        using var timing = RuntimeProfile.Measure("wpf.scene.apply");
        try { RenderPluginScreens(); }
        catch (Exception error) { ShowStartupError(error, "Экран плагина"); return; }
        RefreshPlayerStatus(refreshDiagnostics: false);
        if (scenePresentationSuspended || returningToMenu)
        {
            UpdatePerformanceOverlay(null, null, 0);
            UpdateScreenButtons();
            return;
        }
        // A terminal menu action owns presentation before this snapshot can reopen
        // scene media or overwrite the menu with a completed dialogue frame.
        if (!preview && runtime.Story is { EndAction: "menu" } menuEnd)
        {
            HandleSceneEnd(menuEnd);
            return;
        }
        var settings = runtime.WindowSettings;
        if (settings != renderedSettings)
        {
            Title = translations.Translate(GameTextCategory.MainMenu, settings.Title);
            // Presentation resets must not reapply the same story dimensions to a resized window.
            if (appliedStoryWindowSize != (settings.Width, settings.Height))
            {
                if (renderedSettings == null && vmInitialArea is { } area && WindowState == WindowState.Normal && !fullscreen)
                    ApplyVmBounds(area, settings.Width, settings.Height);
                else
                {
                    if (settings.Width != appliedStoryWindowSize.Width) Width = settings.Width;
                    if (settings.Height != appliedStoryWindowSize.Height) Height = settings.Height;
                }
                appliedStoryWindowSize = (settings.Width, settings.Height);
            }
            Background = Brush(settings.Background);
            bool defaultBackground = settings.Background == project.Engine.Theme.BackgroundColor;
            DefaultBackground.Background = defaultBackground ? EnginePresentation.CreateBackground(project.Engine.Theme) : Background;
            DefaultBackgroundImage.Visibility = defaultBackground ? Visibility.Visible : Visibility.Collapsed;
            UpdateDefaultBackdropVisibility(defaultBackground);
            renderedSettings = settings;
        }
        UpdatePerformance();
        RenderStory();
        RenderVisuals();
        ApplyGameplayUi(runtime.Visuals);
        RenderNarrative();
        RenderScriptHud();
        shaders?.SetFrame(runtime.WindowSettings, runtime.Visuals, runtime.Story);
        // The player clock still services timers and diagnostics between Lua snapshots.
        // Reapplying an unchanged snapshot would dirty WPF layout during animation.
        lastPresentedStory = runtime.Story;
        lastPresentedVisuals = runtime.Visuals;
        lastPresentedWindow = settings;
        HandleSceneEnd(lastPresentedStory);
    }

    private void RenderConsole()
    {
        bool changed = false;
        foreach (string line in pendingOutput.Drain(startupFailed ? 1000 : 100))
        {
            string entry = line + Environment.NewLine;
            terminal?.Write(line);
            lines.Enqueue(entry);
            textLength += entry.Length;
            while (lines.Count > 1000 || textLength > 200_000) textLength -= lines.Dequeue().Length;
            changed = true;
        }
        if (changed)
        {
            var builder = new StringBuilder(textLength);
            foreach (string line in lines) builder.Append(line);
            ConsoleOutput.Text = builder.ToString();
            ConsoleOutputScroll.ScrollToEnd();
        }
        RenderVariables();
    }

    private void RenderStory()
    {
        var frame = runtime.Story;
        if (renderedStory is null || frame.Kind != renderedStory.Kind || frame.Speaker != renderedStory.Speaker ||
            frame.Text != renderedStory.Text || !frame.Options.SequenceEqual(renderedStory.Options))
        {
            SpeakerText.Text = frame.Speaker;
            SpeakerText.Visibility = frame.Speaker.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            DialogueText.Text = frame.Text;
        }
        choicePresentation ??= new(ChoicePanel, ChoiceTimer, button => button.Style = (Style)FindResource(typeof(Button)), ChoiceButton_Click);
        choicePresentation.Display(frame, preferences.Animate && project.Engine.Theme.AnimationEnabled && !clockSuspended &&
            MenuOverlay.Visibility != Visibility.Visible, Brush(project.Engine.Theme.AccentColor));
        PlayerInput.Display(frame);
        PlayerInput.Feedback.Visibility = frame.InputFeedback.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        PlayerInput.SubmitButton.IsEnabled = PlayerInput.CancelButton.IsEnabled = execution == null;
        renderedStory = frame;
        RollbackButton.IsEnabled = execution == null && ready && rollback.Count > 0;
        HistoryButton.IsEnabled = execution == null && ready && runtime.DialogueJournal is { Limit: > 0 };
        AutoDialogueButton.IsEnabled = execution == null && ready;
        ChoicePanel.IsEnabled = execution == null && frame.Kind == "choice";
        ChoicePanel.Visibility = frame.Kind == "choice" ? Visibility.Visible : Visibility.Collapsed;
        SaveButton.IsEnabled = execution == null && ready && CanSaveInScene;
        SaveSelectedButton.IsEnabled = execution == null && ready && CanSaveInScene;
        LoadButton.IsEnabled = execution == null && (saves.Exists("quick") || HasButtonTrigger("load"));
        ContinueButton.IsEnabled = execution == null && (saves.Exists("auto") || saves.Exists("quick"));
        UpdateScreenButtons();
        if (execution == null && ready)
            StatusText.Text = frame.Kind switch { "dialogue" => "Ожидание продолжения", "choice" => "Выберите ответ", "input" => "Введите ответ", "completed" when frame.EndAction != "menu" => "История завершена", _ => "Готово" };
    }

    private void RenderVisuals()
    {
        var scene = runtime.Visuals;
        bool restore = restoreSceneImages;
        restoreSceneImages = false;
        if (scene == renderedVisuals && !restore)
        {
            if (scenePolicyChanged) { RenderBlockEffects(scene); scenePolicyChanged = false; }
            return;
        }
        if (restore || scene.Background != renderedVisuals?.Background) BackgroundImage.Source = LoadImage(scene.Background);
        if (restore || scene.Character != renderedVisuals?.Character) CharacterImage.Source = LoadImage(scene.Character);
        if (restore && project.Engine.Theme.BackgroundImage is { } image) DefaultBackgroundImage.Source = LoadImage(ResourcePaths.Resolve(project.Path, image));
        CharacterImage.HorizontalAlignment = scene.Position switch { "left" => HorizontalAlignment.Left, "right" => HorizontalAlignment.Right, _ => HorizontalAlignment.Center };
        try
        {
            if (!scene.AudioChannels.Any(c => c.Channel == "music") && scene.MusicVersion != renderedVisuals?.MusicVersion)
            {
                if (audioPlayers.TryGetValue("music", out var current)) current.Close();
                activeAudioChannels.Remove("music");
                if (scene.Music != null)
                {
                    var music = GetAudioPlayer("music");
                    music.BufferProfile = project.Engine.Performance.AudioBuffer;
                    music.Open(new Uri(scene.Music), OpeningTrace);
                    music.Play();
                    if (music.Source != null) activeAudioChannels.Add("music");
                }
            }
        }
        catch (Exception ex) { QueueOutput("Ошибка музыки: " + ex.Message); }
        try
        {
            if (!scene.AudioChannels.Any(c => c.Channel == "sfx") && scene.Sound != null && scene.SoundVersion != renderedVisuals?.SoundVersion)
            {
                var sound = GetAudioPlayer("sfx");
                sound.BufferProfile = project.Engine.Performance.AudioBuffer; sound.Open(new Uri(scene.Sound), OpeningTrace); sound.Play(); if (sound.Source != null) activeAudioChannels.Add("sfx");
            }
        }
        catch (Exception ex) { QueueOutput("Ошибка звука: " + ex.Message); }
        RenderBlockEffects(scene);
        scenePolicyChanged = false;
        bool showDefaultBackground = !scene.BackgroundsCleared && runtime.WindowSettings.Background == project.Engine.Theme.BackgroundColor;
        DefaultBackground.Visibility = DefaultBackgroundImage.Visibility = showDefaultBackground ? Visibility.Visible : Visibility.Collapsed;
        UpdateDefaultBackdropVisibility(showDefaultBackground);
        renderedVisuals = scene;
    }

    private BitmapImage? LoadImage(string? path)
    {
        if (path == null) return null;
        try
        {
            return assets.Load(path);
        }
        catch (Exception ex) { QueueOutput("Ошибка изображения: " + ex.Message); return null; }
    }
}
