// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

public partial class GameWindow
{
    private readonly CancellationTokenSource blockFlowLifetime = new();
    private bool pumpingSceneTime;
    private bool clockSuspended;
    private CancellationTokenSource? clockTickOperation;
    private long lastSceneTick = System.Diagnostics.Stopwatch.GetTimestamp();

    private async void PlayerClock_Tick(object? sender, EventArgs e)
    {
        if ((!loaded && !ready) || closed) return;
        UpdatePlayClock();
        if (refreshScreenResources || scenePolicyChanged || !ReferenceEquals(runtime.Story, lastPresentedStory) || !ReferenceEquals(runtime.Visuals, lastPresentedVisuals) ||
            runtime.WindowSettings != lastPresentedWindow)
            RenderOutput();
        else
            RefreshPlayerStatus();
        if (pumpingSceneTime || historyOpen || confirmation != null) return;
        await RunIdleEventAsync();
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        double seconds = Math.Clamp(System.Diagnostics.Stopwatch.GetElapsedTime(lastSceneTick, now).TotalSeconds, .001, 60);
        lastSceneTick = now;
        await PumpSceneTimeAsync(seconds);
        await RunAutomaticDialogueAsync();
    }

    // A clock tick only writes an explicitly requested scene-entry checkpoint; it never steals focus.
    private async Task PumpSceneTimeAsync(double seconds = .1)
    {
        if (pumpingSceneTime || clockSuspended || closed || startupFailed || systemFrozen || historyOpen || !ready || execution != null ||
            MenuOverlay.Visibility == System.Windows.Visibility.Visible || !runtime.Story.NeedsTick) return;
        // The visible characters are interpolated locally. A foreground-only reveal needs
        // one worker tick at its deadline, not a replay entry for every display update.
        if (runtime.Story is { Reveal: not null, HasBackgroundTasks: false, RemainingSeconds: double remaining } reveal)
        {
            double batch = Math.Min(60, remaining);
            if (!ReferenceEquals(reveal, dialogueRevealFrame) || RevealElapsed < batch) return;
            seconds = batch;
        }
        pumpingSceneTime = true;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(blockFlowLifetime.Token);
        clockTickOperation = operation; StopButton.IsEnabled = true;
        var current = runtime;
        try
        {
            var previous = current.Visuals.Scene;
            var previousFrame = current.Story;
            GameCheckpoint? before = null;
            double? timeToAdvance = previousFrame.ChoiceTimer?.RemainingSeconds ?? previousFrame.RemainingSeconds;
            if (project.Engine.Game.RollbackDepth > 0 && (previousFrame.Kind is "dialogue" or "choice") && timeToAdvance <= seconds + 1e-7)
            {
                try { before = await CaptureRollbackPositionAsync(operation.Token); }
                catch (Exception error) when (GameErrorReport.TryGet(error) == null &&
                    error is InvalidOperationException or NotSupportedException or System.IO.InvalidDataException or System.Text.Json.JsonException)
                { QueueOutput("Откат для этого действия недоступен: " + error.Message); }
            }
            await current.TickAsync(seconds, operation.Token);
            await PrepareSceneImagesAsync(previous, operation.Token);
            if (!SameNarrativeStop(previousFrame, current.Story))
            {
                RememberReadDialogue(previousFrame);
                rollForward.Clear();
                if (before != null) rollback.Push(before);
                if (current.Story.Kind != "dialogue" && dialogueHidden) SetDialogueHidden(false);
            }
            var image = NeedsSceneTransition(previous) ? SceneTransitionPresenter.Capture(SceneArea, SceneRasterScale) : null;
            using var cover = image == null ? null : SceneTransitionPresenter.Hold(SceneArea, image);
            if (!closed && ReferenceEquals(current, runtime))
            {
                try { await SaveSceneEntryAsync(operation.Token); }
                catch (Exception error) when (error is not OperationCanceledException && GameErrorReport.TryGet(error) == null) { Notify("Точка входа не сохранена: " + error.Message); }
                cover?.Dispose();
                PresentSceneOutput();
                if (image != null && runtime.Visuals.Scene is { } scene && SceneChanged(previous))
                    await SceneTransitionPresenter.PlayAsync(this, project, SceneArea, image, previous?.Settings.ExitTransition ?? new(),
                        scene.Exited ? new() : scene.Settings.EntryTransition, operation.Token, SceneRasterScale);
            }
        }
        catch (OperationCanceledException) { if (!closed) StatusText.Text = "Фоновое выполнение остановлено"; }
        catch (Exception error)
        {
            if (!closed && ReferenceEquals(current, runtime)) ShowStartupError(error, "Параллельные ветки и таймеры");
        }
        finally
        {
            lastSceneTick = System.Diagnostics.Stopwatch.GetTimestamp();
            clockTickOperation = null; pumpingSceneTime = false;
            if (!closed) StopButton.IsEnabled = execution != null;
        }
    }
}
