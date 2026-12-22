// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace KNE;

public partial class SceneTestingWindow : Window
{
    private readonly ProjectInfo project;
    private readonly EditorSelection selection;
    private readonly bool sceneMode;
    private readonly CancellationTokenSource lifetime = new();
    private SceneTestSession? scene;
    private EditorPreview? frame;
    private bool busy, closed;
    private Task? opening;
    private bool snapshotReady;
    private readonly DispatcherTimer sceneClock = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private long lastSceneTick = System.Diagnostics.Stopwatch.GetTimestamp();
    private Task? closingResources;
    private Size? requestedViewport;
    internal string ProjectPath => project.Path;
    internal async Task CloseForProjectDeletionAsync()
    {
        if (!closed) Close();
        if (closingResources != null) await closingResources;
    }
    private readonly EditorPreviewFactory previews;
    public SceneTestingWindow(ProjectInfo project, EditorSelection selection, bool sceneTest)
        : this(project, selection, sceneTest, new()) { }

    internal SceneTestingWindow(ProjectInfo project, EditorSelection selection, bool sceneTest, EditorPreviewFactory previews)
    {
        this.previews = previews;
        InitializeComponent(); GraphicsEnvironment.SetSettings(this, project.Engine.Performance.LayerGraphics); this.project = project; this.selection = selection; sceneMode = sceneTest;
        Title = (sceneMode ? "Тестировать сцену · " : "Предпросмотр фрейма · ") + project.Title;
        InitializeTestingTriggers();
        Width = project.Engine.Window.Width; Height = project.Engine.Window.Height;
        SceneSurface.UseStandaloneSurface(previews);
        NextFrameButton.Visibility = sceneMode ? Visibility.Visible : Visibility.Collapsed;
        SceneSurface.MouseLeftButtonUp += async (_, e) =>
        {
            if (sceneMode && scene?.Story is { CanAdvance: true, WaitForKey: false } && !GameTriggerInput.UsesOwnInput(e.OriginalSource as DependencyObject))
            { e.Handled = true; await ExecuteAsync(() => scene.AdvanceAsync(lifetime.Token)); }
        };
        PreviewKeyDown += async (_, e) =>
        {
            if (sceneMode && scene?.Story is { CanAdvance: true } story && (e.Key == Key.Space || story.WaitForKey) &&
                !GameTriggerInput.UsesOwnInput(e.OriginalSource as DependencyObject))
            {
                e.Handled = true;
                if (!e.IsRepeat) await ExecuteAsync(() => scene.AdvanceAsync(lifetime.Token));
            }
        };
        sceneClock.Tick += async (_, _) =>
        {
            if (busy || closed) return;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            double seconds = Math.Clamp(System.Diagnostics.Stopwatch.GetElapsedTime(lastSceneTick, now).TotalSeconds, .001, 60);
            lastSceneTick = now;
            if (sceneMode && scene?.Story.NeedsTick == true)
                await ExecuteAsync(() => scene.TickAsync(seconds, lifetime.Token));
        };
    }
    // Once the first frame (or an error) is visible the standalone window
    // belongs to the player of this draft and survives later editor navigation.
    internal void CancelPendingOpening()
    {
        if (!closed && opening?.IsCompleted != true) Close();
    }

    public Task InitializeAsync() => opening ??= ExecuteAsync(async () =>
    {
        if (sceneMode)
        {
            scene = previews.CreateScene(project, selection);
            await scene.RestartAsync(lifetime.Token);
            if (closed) return;
            lastSceneTick = System.Diagnostics.Stopwatch.GetTimestamp();
            sceneClock.Start();
        }
        else
        {
            frame = previews.CreateFrame(project);
            await frame.SeekAsync(selection with { FromMain = false }, lifetime.Token);
            if (!closed) await SeekTextFrameAsync();
        }
    });
    private async void Testing_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyViewport(scene?.Window ?? frame?.Window ?? project.Engine.RuntimeDefaults(project.Title));
        await InitializeAsync();
    }

    private void ApplyViewport(RuntimeWindowSettings settings)
    {
        var viewport = new Size(settings.Width, settings.Height);
        if (!IsLoaded || requestedViewport == viewport) return;
        var client = (FrameworkElement)Content;
        if (client.ActualWidth <= 0 || SceneSurface.ActualHeight <= 0) return;
        // The editor footer sits outside the game's viewport. Count it with
        // the chrome so the client part of both previews has the game aspect.
        double chromeWidth = Math.Max(0, ActualWidth - client.ActualWidth);
        double chromeHeight = Math.Max(0, ActualHeight - SceneSurface.ActualHeight);
        Rect workArea = SystemParameters.WorkArea;
        double scale = Math.Min(1, Math.Min((workArea.Width - chromeWidth) / viewport.Width,
            (workArea.Height - chromeHeight) / viewport.Height));
        if (scale <= 0) return;
        requestedViewport = viewport;
        Width = viewport.Width * scale + chromeWidth;
        Height = viewport.Height * scale + chromeHeight;
        MinWidth = Math.Min(640, Width);
        MinHeight = Math.Min(480, Height);
    }
    private async void Testing_Closed(object? sender, EventArgs e)
    {
        closed = true; sceneClock.Stop(); lifetime.Cancel(); SceneSurface.Stop();
        closingResources = DisposeClosedSessionsAsync();
        await closingResources;
    }
    private async Task DisposeClosedSessionsAsync()
    {
        // A cancelled seek may still be constructing its worker. Let it unwind
        // before disposing the session and its token source.
        if (opening != null) await opening;
        await SceneSurface.WaitForShaderShutdownAsync();
        if (scene != null) await scene.DisposeAsync(); if (frame != null) await frame.DisposeAsync();
        lifetime.Dispose();
    }
    private async Task SeekTextFrameAsync()
    {
        if (frame?.Reached != true) return;
        await frame.SeekTextFrameAsync(lifetime.Token);
        snapshotReady = true;
    }
    private async Task ExecuteAsync(Func<Task> action)
    {
        if (busy || closed) return; busy = true; NextFrameButton.IsEnabled = false; SceneSurface.IsHitTestVisible = false;
        BackFrameButton.IsEnabled = RestartSceneButton.IsEnabled = false;
        try { await action(); if (!closed) await RenderAsync(); }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            if (!closed)
            {
                SceneSurface.ResetPresentation();
                TestingErrorText.Text = GameErrorReport.TryGet(error)?.Message ?? error.GetBaseException().Message;
                TestingErrorOverlay.Visibility = Visibility.Visible;
            }
        }
        finally { busy = false; if (!closed) { SceneSurface.IsHitTestVisible = true; RestartSceneButton.IsEnabled = true; ScheduleTestingTriggers(); } }
    }
    private async Task RenderAsync()
    {
        if (sceneMode && scene != null)
        {
            if (!scene.Completed)
            {
                var view = scene.ReadView();
                await SceneSurface.PrepareImagesAsync(project, view.Visuals, lifetime.Token);
                if (closed) return;
                ApplyViewport(view.Window);
                SceneSurface.DisplayView(project, view, true, true);
            }
            else SceneSurface.StopChoicePresentation();
            SceneEndOverlay.Visibility = scene.Completed ? Visibility.Visible : Visibility.Collapsed;
            BackFrameButton.IsEnabled = scene.CanGoBack;
            NextFrameButton.IsEnabled = !scene.Story.WaitForKey && (scene.Story.CanAdvance ||
                scene.Story.Triggers.Any(trigger => trigger.Matches(new("button", Button: "next"))));
            TestingStatus.Text = "Изолированный тест сцены · " + (selection.Function ?? "сценарий") + DescribeIdentity(scene.Story);
        }
        else if (frame != null)
        {
            var view = frame.ReadView();
            await SceneSurface.PrepareImagesAsync(project, view.Visuals, lifetime.Token);
            if (closed) return;
            ApplyViewport(view.Window);
            SceneSurface.DisplayView(project, view, false, (frame.NeedsChoice || frame.NeedsInput) && !snapshotReady);
            TestingStatus.Text = (frame.NeedsChoice || frame.NeedsInput) && !snapshotReady ? "Выберите ветку или введите ответ, чтобы построить снимок фрейма." :
                frame.Story.Completed ? "После выделенного сегмента нет текстового фрейма." : "Снимок фрейма · " + frame.Status + DescribeIdentity(frame.Story);
        }
    }
    private static string DescribeIdentity(StoryFrame story) => story.Identity is { } identity
        ? $" · фрейм {identity.SceneFrameId} / в игре {identity.GlobalFrameId} · блок {identity.BlockId}" : "";
    private async void Choice_Requested(object? sender, int option) => await ExecuteAsync(async () =>
    {
        if (sceneMode) await scene!.ChooseAsync(option, lifetime.Token);
        else { await frame!.ChooseAsync(option, lifetime.Token); await SeekTextFrameAsync(); }
    });
    private async void Input_Requested(object? sender, TextInputSubmission submission)
    {
        await ExecuteAsync(async () =>
        {
            if (sceneMode) await scene!.SubmitInputAsync(submission.Text, submission.Cancel, lifetime.Token);
            else { await frame!.SubmitInputAsync(submission.Text, submission.Cancel, lifetime.Token); await SeekTextFrameAsync(); }
        });
        if (!closed && (sceneMode && scene?.Story.Kind == "input" || !sceneMode && frame?.NeedsInput == true && !snapshotReady)) SceneSurface.FocusPlayerInput();
    }
    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        var signal = new TriggerSignal("button", Button: "next");
        if (sceneMode && scene?.Story.Triggers.Any(trigger => trigger.Matches(signal)) == true)
        { await ExecuteAsync(() => scene.TriggerAsync(signal, lifetime.Token)); return; }
        if (scene?.Story.CanAdvance == true) await ExecuteAsync(() => scene.AdvanceAsync(lifetime.Token));
    }
    private async void Back_Click(object sender, RoutedEventArgs e) => await ExecuteAsync(async () =>
    {
        ResetTestingTriggers(); SceneSurface.ResetPresentation(); await scene!.BackAsync(lifetime.Token); lastSceneTick = System.Diagnostics.Stopwatch.GetTimestamp();
    });
    private async void Restart_Click(object sender, RoutedEventArgs e) => await ExecuteAsync(async () =>
    {
        ResetTestingTriggers(); SceneSurface.ResetPresentation(); await scene!.RestartAsync(lifetime.Token); lastSceneTick = System.Diagnostics.Stopwatch.GetTimestamp();
    });
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
