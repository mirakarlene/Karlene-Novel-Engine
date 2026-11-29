namespace KNE;

public partial class GameWindow
{
    private bool editorPlaybackStarted;
    private Task shutdown = Task.CompletedTask;

    private Task<SystemReply?> InvokeEditorPresentationAsync(SystemCall call, CancellationToken token)
    {
        switch (call.Operation)
        {
            case "save_delete":
                return Task.FromResult<SystemReply?>(SystemReply.From<object?>(null));
            case "play_time":
                return Task.FromResult<SystemReply?>(SystemReply.From(FrozenFrame ? 0 : ReadPlayTime() / 60d));
            default:
                return FrozenFrame && call.Operation is ("enable_console" or "disable_console" or "minimize_game" or "fullscreen_game" or "windowed_game" or "global_pause" or "show_video")
                    ? Task.FromResult<SystemReply?>(SystemReply.From(true))
                    : InvokeWindowPresentationAsync(call, token);
        }
    }

    private protected async Task InitializeEditorPlaybackAsync()
    {
        if (editorPlaybackStarted) return;
        editorPlaybackStarted = true;
        await RestartEditorPlaybackAsync();
    }

    private protected async Task RestartEditorPlaybackAsync()
    {
        if (startupFailed) RestoreErrorPresentation();
        await ExecuteAsync(async () =>
        {
            ResetEditorPresentation();
            ResetStoryControls();
            await testing!.StartAsync(execution!.Token);
            if (closed) return;
            ready = true;
            ShowGameplay();
            if (FrozenFrame) renderTimer.Stop();
            else renderTimer.Start();
        }, starting: true, operation: "Тестирование сценария");
    }

    private protected Task BackInEditorAsync() => ExecuteAsync(async () =>
    {
        ResetEditorPresentation();
        await testing!.Scene!.BackAsync(execution!.Token);
        if (!closed) ShowGameplay();
    }, operation: "Возврат к предыдущему фрейму");

    private void ResetEditorPresentation()
    {
        ResetTriggerInput();
        StopDialogueReveal();
        DialogueEffects.Reset();
        choicePresentation?.Reset();
        gameplayUi?.Reset();
        sceneEffects?.Stop();
        CloseAudio();
        renderedStory = null;
        renderedVisuals = null;
        handledEnd = null;
        lastSceneTick = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    private protected virtual void OnEditorFramePresented() { }
}
