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
    internal PreviewRun Run { get; }
    private SceneTestSession? scene => Run.Scene;
    private EditorPreview? frame => Run.Frame;
    private bool busy, closed;
    private Task? opening;
    private TaskCompletionSource? drained;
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
    public SceneTestingWindow(ProjectInfo project, EditorSelection selection, bool sceneTest)
        : this(project, selection, sceneTest, new()) { }

    internal SceneTestingWindow(ProjectInfo project, EditorSelection selection, bool sceneTest, EditorPreviewFactory previews)
    {
        InitializeComponent(); GraphicsEnvironment.SetSettings(this, project.Engine.Performance.LayerGraphics); this.project = project; this.selection = selection; sceneMode = sceneTest;
        Title = (sceneMode ? "Тестировать сцену · " : "Предпросмотр фрейма · ") + project.Title;
        InitializeTestingTriggers();
        Width = project.Engine.Window.Width; Height = project.Engine.Window.Height;
        SceneSurface.UseStandaloneSurface(previews);
        Run = previews.CreateRun(project, selection, sceneTest, () => new WpfPreviewReceiver(project, SceneSurface, ApplyViewport));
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
        await Run.StartAsync(lifetime.Token);
        if (sceneMode && !closed)
        {
            lastSceneTick = System.Diagnostics.Stopwatch.GetTimestamp();
            sceneClock.Start();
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
        closed = true; sceneClock.Stop(); lifetime.Cancel();
        closingResources = DisposeClosedSessionsAsync();
        await closingResources;
    }
    private async Task DisposeClosedSessionsAsync()
    {
        // Decoding, seeking and later input commands may all be asynchronous.
        // Drain the active operation before releasing the receiver and worker.
        if (busy)
        {
            drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await drained.Task;
        }
        try { await Run.DisposeAsync(); }
        finally { lifetime.Dispose(); }
    }
    // Surface recovery is exclusive with ticks, input and history navigation.
    // It must not pass through ExecuteAsync, which publishes a new snapshot
    // on success and clears the previous one on failure.
    internal async Task<bool> TryReplaceReceiverAsync(Func<IPreviewReceiver> create)
    {
        if (busy || closed || opening?.IsCompletedSuccessfully != true || Run.Current == null) return false;
        busy = true;
        try
        {
            await Run.ReplaceReceiverAsync(create(), lifetime.Token);
            return !closed;
        }
        catch (OperationCanceledException) when (closed) { return false; }
        finally
        {
            lastSceneTick = System.Diagnostics.Stopwatch.GetTimestamp();
            FinishOperation();
        }
    }

    private void FinishOperation()
    {
        busy = false;
        drained?.TrySetResult();
        if (!closed) ScheduleTestingTriggers();
    }

    private async Task ExecuteAsync(Func<Task> action)
    {
        if (busy || closed) return;
        busy = true;
        NextFrameButton.IsEnabled = false; SceneSurface.IsHitTestVisible = false;
        BackFrameButton.IsEnabled = RestartSceneButton.IsEnabled = false;
        try { await action(); if (!closed) await RenderAsync(); }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            if (!closed)
            {
                Run.ResetPresentation();
                TestingErrorText.Text = GameErrorReport.TryGet(error)?.Message ?? error.GetBaseException().Message;
                TestingErrorOverlay.Visibility = Visibility.Visible;
            }
        }
        finally
        {
            if (!closed) { SceneSurface.IsHitTestVisible = true; RestartSceneButton.IsEnabled = true; }
            FinishOperation();
        }
    }
    private async Task RenderAsync()
    {
        await Run.PublishAsync(lifetime.Token);
        if (closed) return;
        if (sceneMode && scene != null)
        {
            SceneEndOverlay.Visibility = scene.Completed ? Visibility.Visible : Visibility.Collapsed;
            BackFrameButton.IsEnabled = scene.CanGoBack;
            NextFrameButton.IsEnabled = !scene.Story.WaitForKey && (scene.Story.CanAdvance ||
                scene.Story.Triggers.Any(trigger => trigger.Matches(new("button", Button: "next"))));
            TestingStatus.Text = "Изолированный тест сцены · " + (selection.Function ?? "сценарий") + DescribeIdentity(scene.Story);
        }
        else if (frame != null)
        {
            TestingStatus.Text = Run.AwaitingAnswer ? "Выберите ветку или введите ответ, чтобы построить снимок фрейма." :
                frame.Story.Completed ? "После выделенного сегмента нет текстового фрейма." : "Снимок фрейма · " + frame.Status + DescribeIdentity(frame.Story);
        }
    }
    private static string DescribeIdentity(StoryFrame story) => story.Identity is { } identity
        ? $" · фрейм {identity.SceneFrameId} / в игре {identity.GlobalFrameId} · блок {identity.BlockId}" : "";
    private async void Choice_Requested(object? sender, int option) =>
        await ExecuteAsync(() => Run.ChooseAsync(option, lifetime.Token));
    private async void Input_Requested(object? sender, TextInputSubmission submission)
    {
        await ExecuteAsync(() => Run.SubmitAsync(submission.Text, submission.Cancel, lifetime.Token));
        if (!closed && (scene?.Story.Kind == "input" || frame?.NeedsInput == true && Run.AwaitingAnswer)) SceneSurface.FocusPlayerInput();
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
        ResetTestingTriggers(); Run.ResetPresentation(); await scene!.BackAsync(lifetime.Token); lastSceneTick = System.Diagnostics.Stopwatch.GetTimestamp();
    });
    private async void Restart_Click(object sender, RoutedEventArgs e) => await ExecuteAsync(async () =>
    {
        ResetTestingTriggers(); Run.ResetPresentation(); await scene!.RestartAsync(lifetime.Token); lastSceneTick = System.Diagnostics.Stopwatch.GetTimestamp();
    });
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
