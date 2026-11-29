namespace KNE;

/// <summary>Provides the player presentation with editor playback without starting a game session.</summary>
internal sealed class SceneTestingPlayback(ProjectInfo project, EditorSelection selection, bool sceneTest) : IGameSession
{
    internal EditorPreview? Frame { get; private set; }
    internal SceneTestSession? Scene { get; private set; }
    internal bool IsSnapshot => !sceneTest;
    internal bool SnapshotReady { get; private set; }
    internal bool CanAnswer => !IsSnapshot || !SnapshotReady;
    internal string Function => selection.Function ?? "сценарий";
    private string? language;
    internal string? Language
    {
        get => language;
        set { language = value; if (Scene != null) Scene.Language = value; }
    }
    internal int? TextSpeed { get; set; }
    internal Action<string> Output { get; set; } = _ => { };
    internal Func<SystemCall, CancellationToken, Task<SystemReply?>>? PresentationHost { get; set; }

    public StoryFrame Story => Scene?.Story ?? Frame?.Story ?? StoryFrame.Empty;
    public SceneVisuals Visuals => Scene?.Visuals ?? Frame?.Visuals ?? SceneVisuals.Empty;
    public RuntimeWindowSettings WindowSettings => Scene?.Window ?? Frame?.Window ?? project.Engine.RuntimeDefaults(project.Title);
    public double LogicMilliseconds => Scene?.LogicMilliseconds ?? Frame?.LogicMilliseconds ?? 0;
    public DialogueJournalSnapshot? DialogueJournal => Scene?.DialogueJournal ?? Frame?.DialogueJournal;
    public System.Text.Json.JsonElement Variables => Scene?.Variables ?? Frame?.Variables ?? default;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (sceneTest)
        {
            Scene ??= new(project, selection);
            Scene.Language = Language;
            Scene.TextSpeed = TextSpeed;
            Scene.Output = Output;
            Scene.PresentationHost = PresentationHost;
            await Scene.RestartAsync(cancellationToken);
        }
        else
        {
            SnapshotReady = false;
            Frame ??= new(project, Output);
            Frame.Language = Language;
            Frame.TextSpeed = TextSpeed;
            Frame.PresentationHost = PresentationHost;
            await Frame.SeekAsync(selection with { FromMain = false }, cancellationToken);
            await SeekTextFrameAsync(cancellationToken);
        }
    }

    public Task AdvanceAsync(CancellationToken cancellationToken = default) =>
        Scene!.AdvanceAsync(cancellationToken);

    public async Task ChooseAsync(int option, CancellationToken cancellationToken = default)
    {
        if (Scene != null) await Scene.ChooseAsync(option, cancellationToken);
        else
        {
            await Frame!.ChooseAsync(option, cancellationToken);
            await SeekTextFrameAsync(cancellationToken);
        }
    }

    public async Task SubmitInputAsync(string text, bool cancel = false, CancellationToken cancellationToken = default)
    {
        if (Scene != null) await Scene.SubmitInputAsync(text, cancel, cancellationToken);
        else
        {
            await Frame!.SubmitInputAsync(text, cancel, cancellationToken);
            await SeekTextFrameAsync(cancellationToken);
        }
    }

    private async Task SeekTextFrameAsync(CancellationToken token)
    {
        if (Frame?.Reached != true) return;
        for (int step = 0; step < 2000 && Frame.Story.Kind is ("preview" or "wait"); step++)
            await Frame.StepAsync(token);
        if (Frame.Story.Kind is "preview" or "wait")
            throw new InvalidOperationException("Фрейм не найден после 2000 команд. Проверьте цикл в сцене.");
        SnapshotReady = true;
    }

    public Task TickAsync(double seconds, CancellationToken cancellationToken = default) =>
        Scene?.TickAsync(seconds, cancellationToken) ?? Task.CompletedTask;

    public Task TriggerAsync(TriggerSignal signal, CancellationToken cancellationToken = default) =>
        Scene?.TriggerAsync(signal, cancellationToken) ?? Task.CompletedTask;

    public Task ProcessCommandAsync(string command, CancellationToken cancellationToken = default) =>
        Task.FromException(new InvalidOperationException("Команды консоли недоступны в режиме предпросмотра."));

    public Task<GameCheckpoint> GetCheckpointAsync(CancellationToken cancellationToken = default) =>
        Task.FromException<GameCheckpoint>(new NotSupportedException("Предпросмотр не создаёт игровых сохранений."));

    public Task RestoreAsync(GameCheckpoint checkpoint, CancellationToken cancellationToken = default) =>
        Task.FromException(new NotSupportedException("Предпросмотр не загружает игровые сохранения."));

    public async ValueTask DisposeAsync()
    {
        if (Scene != null) await Scene.DisposeAsync();
        if (Frame != null) await Frame.DisposeAsync();
    }
}
