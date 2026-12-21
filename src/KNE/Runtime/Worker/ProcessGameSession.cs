// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace KNE;

internal readonly record struct LogicMeasurement(string Command, double Milliseconds, long CompletedAt);

// Opening is a player capability, not a requirement on every IGameSession
// (e.g. scene preview). It never exposes the worker process or IPC details.
internal interface ISessionOpening
{
    Task<ProjectOpening> InspectOpeningAsync(CancellationToken token);
    Task PrepareOpeningAsync(CancellationToken token);
    Task StartPreMenuAsync(CancellationToken token);
    void ConfigureDialogue(int speed, string? language);
}

/// <summary>Runs Lua outside the UI process and kills the entire worker tree on cancellation or timeout.</summary>
public sealed class ProcessGameSession : IGameSession, ISessionOpening
{
    private readonly ProjectInfo project;
    private readonly Action<string> output;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly object sync = new();
    private Process? worker;
    private WorkerClient? client;
    private Task stderr = Task.CompletedTask;
    private TaskCompletionSource? disposal;
    private SessionSnapshot snapshot;
    // Console/debug notifications can temporarily replace snapshot during a turn.
    // The WPF projection only advances on the final successful reply.
    private SessionSnapshot confirmed;
    private GameCheckpoint? recovery;
    private DialogueJournalSnapshot? dialogueJournal;
    private bool started;
    private readonly bool preview;
    private readonly EditorPreviewSource? editorSource;
    private bool canReturnAfterError;
    private long requestId;
    private volatile bool debuggerPaused;
    private volatile bool systemHostWaiting;
    private GameSystemServices? localSystem;
    internal Func<SystemCall, CancellationToken, Task<SystemReply>>? SystemHost { get; init; }
    internal Func<double>? PlayClock { get; init; }
    internal RuntimeStartupLog? StartupLog { get; init; }
    private int? playerDialogueSpeed;
    internal string? PresentationLanguage { get; set; }
    internal bool ReportPluginFailuresToEditor { get; init; } = true;
    private long dialogueSpeedVersion, appliedDialogueSpeedVersion;
    internal int? InitialDialogueSpeed { init => playerDialogueSpeed = value; }
    internal int? EffectiveDialogueSpeed
    {
        get { lock (sync) return dialogueSpeedVersion != appliedDialogueSpeedVersion ? playerDialogueSpeed : snapshot.DialogueSpeed ?? playerDialogueSpeed; }
    }

    internal void SetPlayerDialogueSpeed(int speed)
    {
        DialogueSpeed.Validate(speed);
        lock (sync) { playerDialogueSpeed = speed; dialogueSpeedVersion++; }
    }
    private double playedSeconds;
    private readonly bool pluginsEnabled;
    private readonly string[] applicationPlugins;
    private readonly string[] disabledApplicationPlugins;
    private readonly string? pluginSandboxMode;
    private readonly string? debuggerPipe;
    public TimeSpan ExecutionLimit { get; }
    public int? WorkerProcessId { get { lock (sync) return worker?.Id; } }
    internal long? WorkerWorkingSet
    {
        get
        {
            lock (sync)
            {
                if (worker == null) return null;
                try { worker.Refresh(); return worker.WorkingSet64; }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
            }
        }
    }
    // A worker can publish variables separately. Capture the transport state, the journal
    // and local diagnostics under the same lock, then project outside the IPC lock.
    internal SessionView ReadView()
    {
        lock (sync)
            return new(confirmed.Window, confirmed.Story, confirmed.Visuals, dialogueJournal,
                confirmed.Variables, confirmed.PluginScreens ?? [], confirmed.Location?.File,
                lastLogicMeasurement?.Milliseconds ?? 0) { Publication = confirmed };
    }

    public RuntimeWindowSettings WindowSettings { get { lock (sync) return snapshot.Window; } }
    public StoryFrame Story { get { lock (sync) return snapshot.Story; } }
    public DialogueJournalSnapshot? DialogueJournal { get { lock (sync) return dialogueJournal; } }
    public SceneVisuals Visuals { get { lock (sync) return snapshot.Visuals; } }
    private LogicMeasurement? lastLogicMeasurement;
    internal LogicMeasurement? LastLogicMeasurement { get { lock (sync) return lastLogicMeasurement; } }
    public double LogicMilliseconds => LastLogicMeasurement?.Milliseconds ?? 0;
    public PreviewLocation? Location { get { lock (sync) return snapshot.Location; } }
    public bool PreviewPaused => Story.Kind == "preview";
    public JsonElement Variables { get { lock (sync) return snapshot.Variables; } }
    public bool CanReturnAfterError { get { lock (sync) return canReturnAfterError && recovery != null; } }

    public ProcessGameSession(ProjectInfo project, Action<string> output, TimeSpan? executionLimit = null, bool preview = false,
        EditorPreviewSource? editorSource = null, bool? pluginsEnabled = null, string? debuggerPipe = null)
    {
        this.project = project ?? throw new ArgumentNullException(nameof(project));
        applicationPlugins = project.ApplicationPlugins.ToArray();
        disabledApplicationPlugins = project.DisabledApplicationPlugins.ToArray();
        pluginSandboxMode = project.PluginSandboxMode;
        this.preview = preview;
        this.pluginsEnabled = (pluginsEnabled ?? EngineLaunch.PluginsEnabled) && project.Engine.Security.AllowPlugins;
        this.editorSource = editorSource;
        this.debuggerPipe = editorSource?.LuaDebug == true ? null : debuggerPipe ?? Environment.GetEnvironmentVariable(RemoteDebugConnection.EnvironmentName);
        this.output = output ?? throw new ArgumentNullException(nameof(output));
        ExecutionLimit = executionLimit ?? TimeSpan.FromSeconds(project.Engine.Game.ExecutionTimeoutSeconds);
        if (ExecutionLimit <= TimeSpan.Zero || ExecutionLimit > TimeSpan.FromHours(1))
            throw new ArgumentOutOfRangeException(nameof(executionLimit));
        confirmed = snapshot = new(project.Engine.RuntimeDefaults(project.Title), StoryFrame.Empty, SceneVisuals.Empty,
            Variables: JsonSerializer.SerializeToElement(new { Globals = new { }, Frames = new { } }));
    }

    public Task StartAsync(CancellationToken cancellationToken = default) => ExecuteAsync("start", cancellationToken);
    Task<ProjectOpening> ISessionOpening.InspectOpeningAsync(CancellationToken token) => InspectOpeningAsync(token);
    Task ISessionOpening.PrepareOpeningAsync(CancellationToken token) => PrepareOpeningAsync(token);
    Task ISessionOpening.StartPreMenuAsync(CancellationToken token) => StartPreMenuAsync(token);
    void ISessionOpening.ConfigureDialogue(int speed, string? language)
    {
        if (EffectiveDialogueSpeed != speed) SetPlayerDialogueSpeed(speed);
        PresentationLanguage = language;
    }

    internal async Task<ProjectOpening> InspectOpeningAsync(CancellationToken token) =>
        (await ExecuteAsync("inspect_opening", token).ConfigureAwait(false)).Opening
        ?? throw new InvalidDataException("Lua-worker не вернул данные запуска.");
    internal Task PrepareOpeningAsync(CancellationToken token) => ExecuteAsync("prepare_opening", token);
    internal async Task<int> SeekPreviewAsync(PreviewSeek target, CancellationToken token) =>
        int.Parse((await ExecuteAsync("seek_preview", token, text: JsonSerializer.Serialize(target)).ConfigureAwait(false)).Text!,
            System.Globalization.CultureInfo.InvariantCulture);
    internal async Task<int> StartPreviewAsync(PreviewSeek target, CancellationToken token) =>
        int.Parse((await ExecuteAsync("start_preview", token, text: JsonSerializer.Serialize(target)).ConfigureAwait(false)).Text!,
            System.Globalization.CultureInfo.InvariantCulture);
    internal Task StartPreMenuAsync(CancellationToken token) => ExecuteAsync("pre_menu", token);
    internal async Task<string?> RunProjectEventAsync(ProjectLifecycleEvent invocation, CancellationToken token) =>
        (await ExecuteAsync("project_event", token, text: JsonSerializer.Serialize(invocation)).ConfigureAwait(false)).Text;
    public IReadOnlyList<string> PluginScreens { get { lock (sync) return snapshot.PluginScreens ?? []; } }
    public async Task<bool> InterceptInputAsync(PluginInput input, CancellationToken cancellationToken = default) =>
        (await ExecuteAsync("plugin_input", cancellationToken, text: JsonSerializer.Serialize(input)).ConfigureAwait(false)).InputHandled;
    public Task NotifyPluginInputAsync(PluginInput input, CancellationToken cancellationToken = default) => ExecuteAsync("plugin_event_input", cancellationToken, text: JsonSerializer.Serialize(input));
    public Task AdvanceAsync(CancellationToken cancellationToken = default) => ExecuteAsync("advance", cancellationToken);
    public Task ChooseAsync(int option, CancellationToken cancellationToken = default)
    {
        var frame = Story;
        if (frame.Kind != "choice") throw new InvalidOperationException("Сценарий не ожидает выбора.");
        if (option < 1 || option > frame.Options.Count) throw new ArgumentOutOfRangeException(nameof(option));
        if (frame.ChoiceOptions != null && !frame.ChoiceOptions[option - 1].IsEnabled)
            throw new InvalidOperationException("Этот вариант выбора заблокирован.");
        return ExecuteAsync("choose", cancellationToken, option: option);
    }
    public Task SubmitInputAsync(string text, bool cancel = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > 8192) throw new ArgumentException("Ответ слишком длинный.", nameof(text));
        return ExecuteAsync("input", cancellationToken, text: text, cancel: cancel);
    }
    public Task TickAsync(double seconds, CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(seconds) || seconds <= 0 || seconds > 60) throw new ArgumentOutOfRangeException(nameof(seconds));
        return Story.NeedsTick ? ExecuteAsync("tick", cancellationToken, seconds: seconds) : Task.CompletedTask;
    }
    public Task ProcessCommandAsync(string command, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        return ExecuteAsync("command", cancellationToken, text: command);
    }
    public Task TriggerAsync(TriggerSignal signal, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(signal); signal.Validate();
        return ExecuteAsync("trigger", cancellationToken, text: JsonSerializer.Serialize(signal, EngineSettings.JsonOptions));
    }
    public async Task<GameCheckpoint> GetCheckpointAsync(CancellationToken cancellationToken = default) =>
        (await ExecuteAsync("checkpoint", cancellationToken).ConfigureAwait(false)).Checkpoint
        ?? throw new InvalidDataException("Состояние игры нельзя сохранить.");
    public Task RestoreAsync(GameCheckpoint checkpoint, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        return ExecuteAsync("restore", cancellationToken, checkpoint: checkpoint);
    }
    public async Task<GameCheckpoint> CaptureCheckpointAsync(CancellationToken cancellationToken = default) =>
        (await ExecuteAsync("capture", cancellationToken).ConfigureAwait(false)).Checkpoint
        ?? throw new InvalidOperationException("Текущую позицию нельзя сохранить для отката.");

    internal GameCheckpoint? CachedRollbackPosition(double playedSeconds)
    {
        lock (sync)
            return recovery is { } position ? position with { PlayedSeconds = playedSeconds, DialogueJournal = null } : null;
    }

    public Task ReturnAsync(CancellationToken cancellationToken = default)
    {
        GameCheckpoint checkpoint;
        lock (sync)
        {
            if (!canReturnAfterError || recovery == null) throw new InvalidOperationException("Нет безопасного сегмента для возврата после перехода.");
            checkpoint = recovery;
        }
        return RestoreAsync(checkpoint, cancellationToken);
    }

    private async Task<WorkerMessage> ExecuteAsync(string command, CancellationToken token, int option = 0,
        string? text = null, GameCheckpoint? checkpoint = null, double seconds = 0, bool cancel = false)
    {
        CancellationToken shutdown;
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposal != null, this);
            shutdown = lifetime.Token;
        }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, shutdown);
        await gate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            if (command is not ("tick" or "checkpoint")) EngineDiagnostics.Trace("Игровой рабочий процесс", command + " · " + project.Title);
            token.ThrowIfCancellationRequested();
            var exchange = ExchangeAsync(command, option, text, checkpoint, linked.Token, seconds, cancel);
            WorkerMessage message;
            try { message = await WaitForExecutionAsync(exchange, linked.Token).ConfigureAwait(false); }
            catch
            {
                linked.Cancel();
                // The gate belongs to this turn until the old connection and its
                // callbacks are finished. A recovered worker must never receive
                // a late variables/debug notification from its predecessor.
                await StopWorkerAsync(exchange).ConfigureAwait(false);
                throw;
            }
            lock (sync)
            {
                if (message.Snapshot != null) confirmed = snapshot = message.Snapshot;
                if (command is not ("checkpoint" or "capture" or "prepare_opening") && message.Snapshot is { } result)
                    lastLogicMeasurement = new(command, result.LogicMilliseconds, Stopwatch.GetTimestamp());
                if (message.DialogueJournal != null) dialogueJournal = message.DialogueJournal;
                if (message.Checkpoint is { } saved)
                    message = message with { Checkpoint = saved with { DialogueJournal = dialogueJournal } };
                recovery = message.Checkpoint;
                canReturnAfterError = false;
                if (command is "start" or "start_preview" or "pre_menu" or "restore") started = true;
            }
            return message;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException)
        {
            if (GameErrorReport.TryGet(ex) == null)
            {
                bool transitionFailure;
                lock (sync)
                {
                    transitionFailure = snapshot.TransitionInProgress;
                    canReturnAfterError = transitionFailure && recovery != null;
                }
                GameErrorReport.Attach(ex, GameErrorReport.Create(project, ex, command switch
                {
                    "start" => "Запуск игры", "advance" => "Продолжение сценария", "choose" => "Выбор ответа",
                    "command" => "Команда отладки", "restore" => "Загрузка сохранения", "input" => "Ввод ответа игрока", _ => "Связь с Lua-worker"
                }) with { TransitionFailure = transitionFailure });
            }
            await StopWorkerAsync().ConfigureAwait(false); throw;
        }
        catch { await StopWorkerAsync().ConfigureAwait(false); throw; }
        finally { gate.Release(); }
    }

    private async Task<WorkerMessage> ExchangeAsync(string command, int option, string? text,
        GameCheckpoint? checkpoint, CancellationToken token, double seconds = 0, bool cancel = false)
    {
        Process process;
        // All worker changes happen under the command gate. Drain an exit
        // between turns before assigning a new client to the session.
        if (worker is { HasExited: true }) await StopWorkerAsync().ConfigureAwait(false);
        bool restart;
        GameCheckpoint? safePoint;
        lock (sync)
        {
            token.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(disposal != null, this);
            restart = worker == null;
            if (restart)
            {
                var info = EngineLaunch.CreateStartInfo();
                info.RedirectStandardInput = true; info.RedirectStandardOutput = true; info.RedirectStandardError = true;
                info.StandardInputEncoding = new UTF8Encoding(false); info.StandardOutputEncoding = Encoding.UTF8; info.StandardErrorEncoding = Encoding.UTF8;
                info.Environment[EngineLaunch.PluginsEnvironment] = pluginsEnabled ? "0" : "1";
                if (string.IsNullOrEmpty(debuggerPipe)) info.Environment.Remove(RemoteDebugConnection.EnvironmentName); else info.Environment[RemoteDebugConnection.EnvironmentName] = debuggerPipe;
                info.ArgumentList.Add("--lua-worker");
                info.ArgumentList.Add(project.Path);
                info.ArgumentList.Add(Path.GetRelativePath(project.Path, project.MainScenePath));
                if (preview) info.ArgumentList.Add("--preview");
                using (StartupLog?.Stage("Windows API · запуск Lua-worker и создание каналов"))
                    worker = Process.Start(info) ?? throw new IOException("Не удалось запустить Lua.");
                client = new(worker.StandardOutput, worker.StandardInput);
                stderr = DrainErrorsAsync(worker.StandardError);
            }
            process = worker!;
            safePoint = recovery;
            if (restart && started && command is not ("start" or "start_preview" or "pre_menu" or "restore") && safePoint == null)
                throw new InvalidOperationException("После остановки требуется перезапустить игру: состояние нельзя восстановить.");
        }
        if (restart && started && command is not ("start" or "start_preview" or "pre_menu" or "restore"))
            await SendAsync(process, new(++requestId, "restore", Checkpoint: safePoint, EditorSource: editorSource), token).ConfigureAwait(false);
        // The worker keeps the original draft for its whole lifetime.
        return await SendAsync(process, new(++requestId, command, option, text, checkpoint, restart ? editorSource : null, seconds, cancel), token).ConfigureAwait(false);
    }

    private async Task<WorkerMessage> SendAsync(Process process, WorkerRequest request, CancellationToken token)
    {
        long speedVersion;
        lock (sync)
        {
            speedVersion = dialogueSpeedVersion;
            request = request with
            {
                DialogueSpeed = playerDialogueSpeed,
                ConfirmedDialogueSpeed = speedVersion != appliedDialogueSpeedVersion
            };
        }
        request = request with { ApplicationPlugins = applicationPlugins, PluginSandboxMode = pluginSandboxMode,
            DisabledApplicationPlugins = disabledApplicationPlugins,
            PlayedSeconds = PlayClock?.Invoke() ?? playedSeconds, Language = PresentationLanguage,
            TraceStartup = StartupLog?.Trace != null && request.Command is "inspect_opening" or "prepare_opening" or "start" or "pre_menu" };
        var connection = client!;
        using var timing = RuntimeProfile.Measure("player.worker.exchange", request.Command, requestId: request.Id, workerPid: process.Id);
        using var exchange = request.TraceStartup ? StartupLog?.Stage("IPC · " + request.Command) : null;
        StartupScope? incoming = null;
        var message = await connection.ExchangeAsync(request, Notify, InvokeSystemAsync, token,
            exchange == null ? null : () => exchange.Children.Stage("Сериализация и отправка запроса"),
            exchange == null ? null : () => incoming = exchange.Children.Stage("Ожидание и чтение ответа Lua-worker"))
            .ConfigureAwait(false);
        if (message.Type == "error")
        {
            lock (sync)
            {
                if (message.Snapshot != null) snapshot = message.Snapshot;
                canReturnAfterError = message.Report?.TransitionFailure == true && recovery != null;
            }
            throw CreateException(message);
        }
        lock (sync) appliedDialogueSpeedVersion = speedVersion;
        if (request.Command == "restore" && request.Checkpoint != null) playedSeconds = request.Checkpoint.PlayedSeconds;
        return message;

        void Notify(WorkerMessage update)
        {
            switch (update.Type)
            {
                case "log": output(update.Text ?? ""); break;
                case "debug_paused": case "debug_running": debuggerPaused = update.Type == "debug_paused"; break;
                case "variables":
                    if (update.Snapshot != null) lock (sync) snapshot = update.Snapshot;
                    break;
                case "startup_timings":
                    foreach (var stage in update.StartupTimings!) StartupLog?.RecordWorker(stage);
                    break;
            }
        }

        async Task<SystemReply> InvokeSystemAsync(SystemCall call, CancellationToken cancellation)
        {
            using var callback = incoming?.Children.Stage("Вызов API плеера · " + call.Operation);
            systemHostWaiting = true;
            try
            {
                if (SystemHost != null) return await SystemHost(call, cancellation).ConfigureAwait(false);
                localSystem ??= new(project);
                localSystem.PlayedSeconds = request.PlayedSeconds;
                return await localSystem.InvokeAsync(call, cancellation).ConfigureAwait(false);
            }
            finally { systemHostWaiting = false; }
        }
    }

    private async Task<WorkerMessage> WaitForExecutionAsync(Task<WorkerMessage> exchange, CancellationToken token)
    {
        var remaining = ExecutionLimit; long last = Stopwatch.GetTimestamp();
        while (!exchange.IsCompleted)
        {
            await Task.WhenAny(exchange, Task.Delay(50, token)).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            long now = Stopwatch.GetTimestamp(); if (!debuggerPaused && !systemHostWaiting) remaining -= Stopwatch.GetElapsedTime(last, now); last = now;
            if (remaining <= TimeSpan.Zero) throw new TimeoutException("Превышено время выполнения игрового worker.");
        }
        return await exchange.ConfigureAwait(false);
    }

    private Exception CreateException(WorkerMessage message)
    {
        Exception error = message.ErrorType switch
        {
        nameof(InvalidDataException) => new InvalidDataException(message.Error),
        nameof(InvalidOperationException) => new InvalidOperationException(message.Error),
        nameof(ArgumentException) => new ArgumentException(message.Error),
        nameof(ArgumentOutOfRangeException) => new ArgumentOutOfRangeException(null, message.Error),
        nameof(FileNotFoundException) => new FileNotFoundException(message.Error),
        nameof(TimeoutException) => new TimeoutException(message.Error),
            _ => new InvalidOperationException("Ошибка Lua: " + message.Error)
        };
        if (message.Report != null)
        {
            GameErrorReport.Attach(error, message.Report);
            if (message.Report.PluginFailure && ReportPluginFailuresToEditor)
                PluginFailure.Report(error, message.Report.File ?? "Игровой worker", message.Report.Operation);
        }
        return error;
    }

    private static async Task DrainErrorsAsync(StreamReader reader)
    {
        // Never allow redirected stderr to fill its pipe, without retaining an unbounded log.
        var buffer = new char[1024];
        try { while (await reader.ReadAsync(buffer).ConfigureAwait(false) != 0) { } }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
    }

    // Only the gate holder can detach the connection. Do not hold sync while
    // awaiting pipe readers: notifications may themselves take the snapshot lock.
    private async Task StopWorkerAsync(Task? interrupted = null)
    {
        Process? process;
        Task drain;
        lock (sync)
        {
            process = worker;
            if (process == null) return;
            worker = null;
            client = null;
            debuggerPaused = false;
            drain = stderr;
            stderr = Task.CompletedTask;
        }
        using (process)
        {
            // Accessing the redirected readers and writer transfers ownership
            // to us. Process.Dispose alone leaves their pipe handles open.
            using var output = process.StandardOutput;
            using var errors = process.StandardError;
            var input = process.StandardInput;
            try
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (process.HasExited) { }
                await process.WaitForExitAsync().ConfigureAwait(false);
                await drain.ConfigureAwait(false);
                if (interrupted != null)
                {
                    // Let the last read or callback unwind before closing the
                    // streams. The caller rethrows the original turn failure.
                    try { await interrupted.ConfigureAwait(false); }
                    catch { }
                }
            }
            finally
            {
                // A failed send can leave buffered data for a dead worker.
                try { input.Dispose(); }
                catch (IOException) { }
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        TaskCompletionSource completion;
        lock (sync)
        {
            if (disposal != null) return new(disposal.Task);
            disposal = completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        // Publish the shared completion before cancellation can reenter disposal.
        _ = DisposeCoreAsync(completion);
        return new(completion.Task);
    }

    private async Task DisposeCoreAsync(TaskCompletionSource completion)
    {
        try
        {
            try { lifetime.Cancel(); }
            finally
            {
                await gate.WaitAsync().ConfigureAwait(false);
                try { await StopWorkerAsync().ConfigureAwait(false); }
                finally { lifetime.Dispose(); gate.Release(); }
            }
            completion.TrySetResult();
        }
        catch (Exception error) { completion.TrySetException(error); }
    }
}
