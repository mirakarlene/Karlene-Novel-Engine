// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace KNE;

public partial class GameWindow : IPlayerWindow
{
    string IPlayerWindow.ProjectPath => ProjectPath;
    void IPlayerWindow.ClearResourceCache() => ClearResourceCache();
    void IPlayerWindow.ReloadPerformanceSettings() => ReloadPerformanceSettings();
    Task IPlayerWindow.CloseForProjectDeletionAsync() => CloseForProjectDeletionAsync();

    private readonly SceneAssetCache assets = new();
    internal void ClearResourceCache() => assets.Clear();
    private ScenePerformanceSettings activeScenePerformance = new();
    private string? performanceScene;
    private string? performanceFunction;
    private (string File, string Function)? preparedImageScene;
    private bool scenePolicyChanged;
    private readonly TextBlock performanceText = new() { Foreground = Brushes.White, FontFamily = new("Consolas"), FontSize = 12 };
    private Border? performanceOverlay;
    private TimeSpan? lastCompositionFrame;
    private long lastPerformanceReport;
    private bool? lastFpsOverride;
    private readonly HashSet<string> rendererWarnings = [];
    internal string ProjectPath => project.Path;
    internal Task CloseForProjectDeletionAsync()
    {
        exitApproved = true;
        if (!closed) Close();
        return windowCleanup ?? Task.CompletedTask;
    }
    /// <summary>Applies saved graphics and scene policies to an already open game, without restarting its story.</summary>
    internal void ReloadPerformanceSettings()
    {
        var saved = PerformanceSettingsStore.LoadProject(project.Path);
        var scenes = PerformanceSettingsStore.LoadScenes(project.Path);
        var active = project.Engine.Performance;
        active.Graphics = saved.Graphics; active.Preloading = saved.Preloading; active.PreloadScenes = saved.PreloadScenes;
        active.RenderProxy = saved.RenderProxy; active.SkiaBackend = saved.SkiaBackend; active.AudioBackend = saved.AudioBackend;
        rendererWarnings.Clear();
        UpdateAudioBackend(active.AudioBackend);
        active.UnloadPreviousScene = saved.UnloadPreviousScene; active.AudioBuffer = saved.AudioBuffer; active.MaxAsyncTasks = saved.MaxAsyncTasks;
        active.FpsCounter = saved.FpsCounter; active.StatisticsOverlay = saved.StatisticsOverlay;
        active.ShaderDiagnostics = saved.ShaderDiagnostics; active.RenderDiagnostics = saved.RenderDiagnostics;
        active.SceneDiagnostics = saved.SceneDiagnostics;
        active.FpsCorner = saved.FpsCorner; active.LoadingIndicator = saved.LoadingIndicator;
        active.DragDiagnostics = saved.DragDiagnostics;
        UpdateDiagnosticDragHandles();
        if (active.DisableDefaultAnimations != saved.DisableDefaultAnimations)
        {
            active.DisableDefaultAnimations = saved.DisableDefaultAnimations;
            ConfigureDefaultBackdrop();
            UpdateDefaultBackdropVisibility(renderedVisuals?.BackgroundsCleared != true &&
                renderedSettings?.Background == project.Engine.Theme.BackgroundColor);
        }
        bool reopen = IsConsoleOpen && (active.ConsoleMode != saved.ConsoleMode || active.ConsoleHotkey != saved.ConsoleHotkey);
        if (reopen) SetConsoleVisible(false, focus: false);
        active.ConsoleMode = saved.ConsoleMode; active.ConsoleHotkey = saved.ConsoleHotkey;
        if (reopen) SetConsoleVisible(true, focus: false);
        project.Engine.ScenePerformance.Scenes = scenes.Scenes;
        project.Engine.ScenePerformance.Functions = scenes.Functions;
        bool textureChanged = GraphicsEnvironment.GetSettings(this).TextureQuality != saved.Graphics.TextureQuality;
        assets.Configure(saved.Graphics); GraphicsEnvironment.SetSettings(this, saved.LayerGraphics);
        if (textureChanged)
        {
            if (!scenePresentationSuspended)
            {
                BackgroundImage.Source = LoadImage(runtime.Visuals.Background);
                CharacterImage.Source = LoadImage(runtime.Visuals.Character);
                DefaultBackgroundImage.Source = project.Engine.Theme.BackgroundImage == null ? null : LoadImage(ResourcePaths.Resolve(project.Path, project.Engine.Theme.BackgroundImage));
            }
            gameplayUi?.Reset();
            refreshScreenResources = true; scenePolicyChanged = true;
            if (activeScreen is { } screen) ShowLayout(screen);
        }
        performanceScene = null; lastPerformanceReport = 0; lastCompositionFrame = null;
        if (!scenePresentationSuspended) UpdatePerformance();
    }
    private void ConfigureDefaultBackdrop() => AnimatedBackdrop.Configure(project.Engine.Theme,
        preferences.Animate && !project.Engine.Performance.DisableDefaultAnimations);

    private void UpdateDefaultBackdropVisibility(bool showDefaultBackground) =>
        AnimatedBackdrop.Visibility = showDefaultBackground && project.Engine.Theme.BackgroundImage == null &&
            !project.Engine.Performance.DisableDefaultAnimations ? Visibility.Visible : Visibility.Collapsed;

    private void PerformanceRendering(object? sender, EventArgs args)
    {
        if (!IsVisible || WindowState == WindowState.Minimized || systemFrozen) return;
        RenderGlobalTimer(renderedVisuals ?? SceneVisuals.Empty);
        // This is the WPF compositor's cadence. A second frame cap here discarded
        // valid presentations on top of the caps already used by the render layers.
        if (performanceOverlay?.IsVisible == true && args is RenderingEventArgs frame && lastCompositionFrame != frame.RenderingTime)
        {
            lastCompositionFrame = frame.RenderingTime;
            GraphicsEnvironment.For(this).Presented();
        }
    }

    private bool trackingRendering;

    private void RefreshRenderingSubscription()
    {
        // A persistent WPF Rendering subscription keeps the compositor active even
        // on a static scene. Only the on-screen timer or FPS measurement needs it.
        bool showTimer = ScriptHud.Visibility == Visibility.Visible && GlobalTimerText.Visibility == Visibility.Visible;
        var settings = project.Engine.Performance;
        bool showFps = performanceOverlay?.Visibility == Visibility.Visible &&
            (runtime.Visuals.FpsVisible ?? (settings.FpsCounter || settings.StatisticsOverlay));
        bool track = IsLoaded && IsVisible && !closed && !startupFailed && WindowState != WindowState.Minimized && (showTimer || showFps);
        if (track == trackingRendering) return;
        trackingRendering = track;
        if (track) CompositionTarget.Rendering += PerformanceRendering;
        else CompositionTarget.Rendering -= PerformanceRendering;
    }

    private void InitializePerformance()
    {
        var settings = project.Engine.Performance;
        GraphicsEnvironment.SetSettings(this, settings.LayerGraphics);
        UpdateAudioBackend(settings.AudioBackend);
        assets.Configure(settings.Graphics);
        IsVisibleChanged += (_, _) => RefreshRenderingSubscription();
        StateChanged += (_, _) => RefreshRenderingSubscription();
        ScriptHud.IsVisibleChanged += (_, _) => RefreshRenderingSubscription();
        GlobalTimerText.IsVisibleChanged += (_, _) => RefreshRenderingSubscription();
        diagnosticConsole = settings.DebugMode && (StandalonePlayer.Current is not { TestBuild: false } || project.Engine.Security.ReleaseDebugConsole);
        if (diagnosticConsole) Panel.SetZIndex(DebugOverlay, 109); // Above the splash, with system prompts still on top.
        DebugOverlay.Visibility = diagnosticConsole && settings.ConsoleMode == "embedded" ? Visibility.Visible : Visibility.Collapsed;
        CommandInput.ToolTip = $"Команда отладки: Enter. {settings.ConsoleHotkey} — закрыть консоль.";
        performanceOverlay = new Border { Child = performanceText, Background = new SolidColorBrush(Color.FromArgb(210, 20, 16, 30)), Padding = new(8), Margin = new(12), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        var diagnosticsStage = new Grid { Width = GameStage.Width, Height = GameStage.Height };
        diagnosticsStage.Children.Add(performanceOverlay);
        // Match the logical game surface while painting above the menu.
        var diagnosticsViewport = new Viewbox { Child = diagnosticsStage, Stretch = Stretch.Uniform };
        Panel.SetZIndex(diagnosticsViewport, 108);
        ((Grid)Content).Children.Add(diagnosticsViewport);
        bool CanDrag() => project.Engine.Performance.DragDiagnostics;
        consoleDragOffset = EnableDiagnosticDrag(DebugOverlay, StatusText, (FrameworkElement)Content, () => CanDrag() && detachedConsole == null);
        EnableDiagnosticDrag(performanceOverlay, performanceOverlay, diagnosticsStage, CanDrag);
        EnableDiagnosticDrag(NoticePanel, NoticePanel, (FrameworkElement)Content, CanDrag);
        UpdateDiagnosticDragHandles();
    }

    private void UpdateAudioBackend(string backend)
    {
        foreach (var player in audioPlayers.Values) player.Backend = backend;
    }

    internal void ReportRendererFallback(string warning)
    {
        if (!rendererWarnings.Add(warning)) return;
        EngineDiagnostics.Trace("Графика игры", warning);
        QueueOutput(warning);
        Notify(warning);
    }
    private int lastPresentedObjectCount;

    private void UpdatePerformance() =>
        ApplyPerformance(runtime.Visuals, (runtime as ProcessGameSession)?.Location?.File, runtime.LogicMilliseconds);

    private void ApplyPerformance(SceneVisuals visuals, string? location, double logicMilliseconds)
    {
        string? path = visuals.Scene?.File ?? location;
        string? function = visuals.Scene?.Function;
        if (path != null && Path.IsPathFullyQualified(path)) path = Path.GetRelativePath(project.Path, path);
        path = path?.Replace('\\', '/');
        shaders?.SetScene(path, function);
        if (shaders != null) _ = shaders.SetActiveAsync(visuals.ShaderSuppressions.Length == 0 ? visuals.Shaders : []);
        if (path != performanceScene || function != performanceFunction)
        {
            // Some callers publish a session snapshot directly. Preserve the unload policy
            // even if the snapshot did not pass through the asynchronous scene preparation.
            if (performanceScene != null && project.Engine.Performance.UnloadPreviousScene &&
                visuals.Scene is { } scene && preparedImageScene != (scene.File, scene.Function))
                assets.RetainForScene(project, visuals);
            performanceScene = path; performanceFunction = function; activeScenePerformance = project.Engine.ScenePerformance.For(path, function);
            AnimatedBackdrop.SetQuality(activeScenePerformance.EffectsQuality);
            sceneEffects?.Stop(); scenePolicyChanged = true;
        }
        var telemetry = GraphicsEnvironment.For(this);
        int objects = (visuals.Background == null ? 0 : 1) + (visuals.Character == null ? 0 : 1) + ScriptScreenCanvas.Children.Count + MainScriptScreenCanvas.Children.Count;
        lastPresentedObjectCount = objects;
        if (path != null) SceneMetrics.Record(project.Path, path, logicMilliseconds, telemetry.DrawCalls, objects);
        UpdatePerformanceOverlay(path, function, objects);
    }

    private bool ShowsPerformanceDiagnostics(bool? fpsOverride)
    {
        var settings = project.Engine.Performance;
        return (fpsOverride ?? (settings.FpsCounter || settings.StatisticsOverlay)) ||
            settings.StatisticsOverlay || settings.ShaderDiagnostics || settings.RenderDiagnostics || settings.SceneDiagnostics;
    }

    private void UpdatePerformanceOverlay(string? path, string? function, int objects)
    {
        var settings = project.Engine.Performance;
        if (performanceOverlay == null) return;
        bool? fpsOverride = runtime.Visuals.FpsVisible;
        bool showFps = fpsOverride ?? (settings.FpsCounter || settings.StatisticsOverlay);
        if (lastFpsOverride != fpsOverride) { lastFpsOverride = fpsOverride; lastPerformanceReport = 0; }
        performanceOverlay.Visibility = ShowsPerformanceDiagnostics(fpsOverride) ? Visibility.Visible : Visibility.Collapsed;
        RefreshRenderingSubscription();
        if (performanceOverlay.Visibility != Visibility.Visible) return;
        performanceOverlay.HorizontalAlignment = settings.FpsCorner.EndsWith("left", StringComparison.Ordinal) ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        performanceOverlay.VerticalAlignment = settings.FpsCorner.StartsWith("top", StringComparison.Ordinal) ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        long now = Stopwatch.GetTimestamp();
        if (lastPerformanceReport != 0 && Stopwatch.GetElapsedTime(lastPerformanceReport, now).TotalSeconds < 1) return;
        lastPerformanceReport = now;
        var telemetry = GraphicsEnvironment.For(this);
        performanceText.Text = showFps ? $"FPS компоновки: {telemetry.Fps:F1}" : "";
        if (settings.StatisticsOverlay)
        {
            using var process = Process.GetCurrentProcess();
            if (showFps) performanceText.Text += "\n";
            var logic = runtime is ProcessGameSession { LastLogicMeasurement: { } sample }
                ? $"{sample.Command} · {sample.Milliseconds:F2} мс · {Stopwatch.GetElapsedTime(sample.CompletedAt).TotalSeconds:F1} с назад"
                : "н/д";
            performanceText.Text += $"API: {(telemetry.Backend.Length == 0 ? "WPF / ожидание кадра" : telemetry.Backend)}\nRAM: {process.WorkingSet64 / 1048576d:F1} МБ\nVRAM: н/д; ресурсы KNE: {telemetry.AllocatedBytes / 1048576d:F1} МБ\nDraw Calls слоя: {telemetry.DrawCalls?.ToString() ?? "н/д"}\nЛогика: {logic}\nОбъектов сцены: {objects}";
            if (settings.RenderProxy != "veldrid") performanceText.Text += "\nПользовательские шейдеры: Veldrid";
            if (telemetry.Error != null) performanceText.Text += "\nРезерв WPF: " + telemetry.Error;
        }
        var details = new List<string>();
        if (settings.ShaderDiagnostics)
        {
            var names = shaders?.ActiveProgramPaths.Select(Path.GetFileName).ToArray() ?? [];
            details.Add("Шейдеры: " + (names.Length == 0 ? "нет активных" : "Veldrid\n" + string.Join("\n", names)));
        }
        if (settings.RenderDiagnostics)
        {
            string selected = ProjectPerformanceSettings.RenderProxies.First(proxy => proxy.Value == settings.RenderProxy).Label;
            string actual = telemetry.RendererDescription;
            details.Add("Прокси в проекте: " + selected + "\nПрокси и API кадра: " +
                (actual.Length == 0 ? "ожидание кадра WPF" : actual));
        }
        if (settings.SceneDiagnostics) details.Add($"Сцена: {path ?? "—"}\nФункция: {function ?? "—"}");
        if (details.Count != 0)
        {
            if (performanceText.Text.Length != 0) performanceText.Text += "\n";
            performanceText.Text += string.Join("\n", details);
        }
    }
    private async Task PrepareSceneImagesAsync(SceneRuntimeState? previous, CancellationToken token)
    {
        var visuals = runtime.Visuals;
        var current = visuals.Scene;
        if (closed || current == null || current.Exited ||
            previous?.File == current.File && previous.Function == current.Function) return;
        bool unload = previous != null && project.Engine.Performance.UnloadPreviousScene;
        string path = Path.IsPathFullyQualified(current.File) ? Path.GetRelativePath(project.Path, current.File) : current.File;
        try
        {
            if (project.Engine.Performance.Preloading) await assets.PreloadAsync(project, path, visuals, unload, token);
            else if (unload) assets.RetainForScene(project, visuals);
            preparedImageScene = (current.File, current.Function);
        }
        catch (Exception error) when (error is not OperationCanceledException and not OutOfMemoryException)
        { EngineDiagnostics.Trace("Предзагрузка ресурсов", error.Message); }
    }
}
