// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace KNE;

internal sealed record WorkerRequest(long Id, string Command, int Option = 0, string? Text = null, GameCheckpoint? Checkpoint = null,
    EditorPreviewSource? EditorSource = null, double Seconds = 0, bool Cancel = false, string[]? ApplicationPlugins = null,
    SystemReply? SystemReply = null, double PlayedSeconds = 0, int? DialogueSpeed = null, bool ConfirmedDialogueSpeed = false, string? Language = null,
    string? PluginSandboxMode = null, string[]? DisabledApplicationPlugins = null, bool TraceStartup = false);
internal sealed record SessionSnapshot(RuntimeWindowSettings Window, StoryFrame Story, SceneVisuals Visuals,
    PreviewLocation? Location = null, JsonElement Variables = default, bool TransitionInProgress = false, double LogicMilliseconds = 0,
    IReadOnlyList<string>? PluginScreens = null, int? DialogueSpeed = null);
internal sealed record ProjectOpening(string EntryPath, bool UsesFiles);
internal sealed record WorkerMessage(string Type, long Id = 0, string? Text = null, SessionSnapshot? Snapshot = null,
    GameCheckpoint? Checkpoint = null, string? Error = null, string? ErrorType = null, GameErrorReport? Report = null, bool InputHandled = false,
    SystemCall? SystemCall = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    DialogueJournalSnapshot? DialogueJournal = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    ProjectOpening? Opening = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    StartupTiming[]? StartupTimings = null);

internal static class LuaWorker
{
    public static async Task<int> RunAsync(string projectPath, string? scenePath = null, bool preview = false)
    {
        using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        object outputLock = new();
        var requests = new BoundedLineReader(input);
        void Send(WorkerMessage message)
        {
            if (message.Type == "log" && message.Text is { Length: > 4096 } text)
                message = message with { Text = text[..4096] + "…" };
            lock (outputLock)
            {
                string payload;
                using (RuntimeProfile.Measure("worker.serialize", message.Type, requestId: message.Id))
                    payload = JsonSerializer.Serialize(message);
                using (RuntimeProfile.MeasureMessage(message.Type, message.Id, payload))
                    output.WriteLine(payload);
            }
        }
        try
        {
            if (await requests.ReadLineAsync().ConfigureAwait(false) is not { } firstLine) return 0;
            var first = JsonSerializer.Deserialize<WorkerRequest>(firstLine)
                ?? throw new InvalidDataException("Пустой запрос рабочего процесса.");
            var stages = new List<StartupTiming>();
            StartupTrace? CreateTrace(bool enabled) => enabled ? new StartupTrace(stage =>
            {
                lock (stages) if (stages.Count < 1536) stages.Add(stage);
            }) : null;
            void FlushStartup(long requestId)
            {
                if (stages.Count == 0) return;
                // Send batches after measurement so diagnostics do not write
                // through the pipe in the middle of plugin or library work.
                foreach (var batch in stages.Chunk(64)) Send(new("startup_timings", requestId, StartupTimings: batch));
                stages.Clear();
            }
            ProjectInfo project;
            using (var read = CreateTrace(first.TraceStartup)?.Stage("Загрузка настроек и файлов проекта"))
                project = await ProjectLoader.LoadProjectAsync(projectPath, CancellationToken.None, read?.Children).ConfigureAwait(false);
            if (scenePath != null)
            {
                // The UI may preview a scene without changing the project's persisted entry point.
                _ = PathSafety.ResolveRelative(project.Path, scenePath);
                project.Configuration.EntryPoints ??= new EntryPoints();
                project.Configuration.EntryPoints.MainScene = scenePath;
            }
            LuaRuntime? runtime = null;
            EditorPreviewSource? draft = null;
            using var debug = WorkerDebugConnection.Connect(paused => Send(new(paused ? "debug_paused" : "debug_running")));
            var queue = Channel.CreateBounded<WorkerRequest>(1);
            queue.Writer.TryWrite(first);
            long activeRequestId = 0;
            StartupTrace? activeStartup = null;
            async Task<SystemReply> CallHostAsync(SystemCall call, CancellationToken token)
            {
                using var timing = RuntimeProfile.Measure("worker.host.wait", requestId: activeRequestId);
                using var exchange = activeStartup?.Stage("IPC · вызов API плеера " + call.Operation);
                Send(new("system", activeRequestId, SystemCall: call));
                var reply = await queue.Reader.ReadAsync(token).ConfigureAwait(false);
                if (reply.Command != "system_result" || reply.Id != activeRequestId || reply.SystemReply == null)
                    throw new InvalidDataException("Нарушен порядок системных ответов.");
                return reply.SystemReply;
            }
            _ = Task.Run(async () =>
            {
                try
                {
                    while (await requests.ReadLineAsync().ConfigureAwait(false) is { } line)
                    {
                        var request = JsonSerializer.Deserialize<WorkerRequest>(line)
                            ?? throw new InvalidDataException("Пустой запрос рабочего процесса.");
                        await queue.Writer.WriteAsync(request).ConfigureAwait(false);
                    }
                    // The UI disappeared or closed its pipe. Exit even if Lua disabled its hook.
                    Environment.Exit(0);
                }
                catch (Exception ex)
                {
                    try { Send(new("fatal", Error: ex.Message)); }
                    finally { Environment.Exit(1); }
                }
            });
            DialogueJournalSnapshot? lastJournal = null;
            bool publishingSeek = false;
            await foreach (var request in queue.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                using var timing = RuntimeProfile.Measure("worker.request", request.Command, requestId: request.Id);
                try
                {
                    if (runtime == null)
                    {
                        draft = request.EditorSource;
                        project.ApplicationPlugins = ApplicationPluginFiles.Normalize(request.ApplicationPlugins);
                        project.PluginSandboxMode = request.PluginSandboxMode == null ? null : PluginSandbox.Normalize(request.PluginSandboxMode);
                        project.DisabledApplicationPlugins = ApplicationPluginFiles.Normalize(request.DisabledApplicationPlugins);
                    }
                    activeRequestId = request.Id;
                    activeStartup = CreateTrace(request.TraceStartup);
                    runtime ??= new LuaRuntime(project, line => Send(new("log", Text: line)),
                        TimeSpan.FromHours(1), interactive: true, preview: preview, editorSource: draft,
                        variablesUpdated: value =>
                        {
                            if (!publishingSeek) Send(new("variables", activeRequestId, Snapshot: new(runtime!.WindowSettings, runtime.DisplayStory, runtime.Visuals,
                                runtime.Location, value, runtime.TransitionInProgress, DialogueSpeed: runtime.CurrentDialogueSpeed)));
                        }, debugger: debug?.Debugger)
                    {
                        SystemHost = CallHostAsync,
                        SendCommandVariablesSeparately = false,
                        // LoadProjectAsync has already indexed this fresh worker's project.
                        UseLoadedProjectFiles = true
                    };
                    await runtime.SetPlayerDialogueSpeedAsync(request.DialogueSpeed,
                        confirmed: request.ConfirmedDialogueSpeed && request.Command != "restore").ConfigureAwait(false);
                    runtime.SetPresentationLanguage(request.Language);
                    runtime.PlayedSeconds = request.Checkpoint?.PlayedSeconds ?? request.PlayedSeconds;
                    long logicStarted = Stopwatch.GetTimestamp();
                    bool inputHandled = false;
                    string? eventText = null;
                    switch (request.Command)
                    {
                        case "inspect_opening":
                            ProjectOpening opening;
                            using (activeStartup?.Stage("Диск · чтение сценариев и точек входа"))
                                opening = runtime.InspectOpening();
                            FlushStartup(request.Id);
                            Send(new("result", request.Id, Opening: opening));
                            continue;
                        case "prepare_opening":
                            using (var preparation = activeStartup?.Stage("Подготовка Lua и сценариев"))
                                await runtime.PrepareOpeningAsync(trace: preparation?.Children).ConfigureAwait(false);
                            if (!preview) StartupTrace.CollectYoungGeneration(activeStartup);
                            FlushStartup(request.Id);
                            Send(new("result", request.Id, Snapshot: new(runtime.WindowSettings, runtime.DisplayStory, runtime.Visuals,
                                runtime.Location, runtime.Variables, runtime.TransitionInProgress, DialogueSpeed: runtime.CurrentDialogueSpeed)));
                            continue;
                        case "start":
                            using (activeStartup?.Stage("Lua · запуск первой сцены"))
                                await runtime.StartAsync().ConfigureAwait(false);
                            break;
                        case "pre_menu":
                            using (activeStartup?.Stage("Lua · запуск пролога"))
                                await runtime.StartPreMenuAsync().ConfigureAwait(false);
                            break;
                        case "project_event":
                            eventText = await runtime.RunProjectEventAsync(JsonSerializer.Deserialize<ProjectLifecycleEvent>(request.Text!)
                                ?? throw new InvalidDataException("Не указано событие проекта.")).ConfigureAwait(false);
                            break;
                        case "advance": await runtime.AdvanceAsync().ConfigureAwait(false); break;
                        case "start_preview":
                        case "seek_preview":
                            if (draft == null) throw new InvalidOperationException("Поиск фрейма доступен в предпросмотре.");
                            var seek = JsonSerializer.Deserialize<PreviewSeek>(request.Text!) ?? throw new InvalidDataException("Нет цели предпросмотра.");
                            // Keep source stepping within the worker. Send one snapshot at the next
                            // requested stop so the dispatcher is free to handle other editor actions.
                            publishingSeek = true;
                            try
                            {
                                if (request.Command == "start_preview") await runtime.StartAsync().ConfigureAwait(false);
                                eventText = (await SeekPreviewAsync(runtime, seek).ConfigureAwait(false)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                            }
                            finally { publishingSeek = false; }
                            break;
                        case "choose": await runtime.ChooseAsync(request.Option).ConfigureAwait(false); break;
                        case "input": await runtime.SubmitInputAsync(request.Text ?? "", request.Cancel).ConfigureAwait(false); break;
                        case "tick": await runtime.TickAsync(request.Seconds).ConfigureAwait(false); break;
                        case "trigger": await runtime.TriggerAsync(JsonSerializer.Deserialize<TriggerSignal>(request.Text!, EngineSettings.JsonOptions)!).ConfigureAwait(false); break;
                        case "command": await runtime.ProcessCommandAsync(request.Text!).ConfigureAwait(false); break;
                        case "restore":
                            await runtime.RestoreAsync(request.Checkpoint!).ConfigureAwait(false);
                            if (request.ConfirmedDialogueSpeed)
                                await runtime.SetPlayerDialogueSpeedAsync(request.DialogueSpeed, confirmed: true).ConfigureAwait(false);
                            break;
                        case "checkpoint": case "capture": break;
                        case "plugin_input": inputHandled = await runtime.InterceptInputAsync(JsonSerializer.Deserialize<PluginInput>(request.Text!)!).ConfigureAwait(false); break;
                        case "plugin_event_input": await runtime.NotifyPluginInputAsync(JsonSerializer.Deserialize<PluginInput>(request.Text!)!).ConfigureAwait(false); break;
                        default: throw new InvalidDataException("Неизвестная команда рабочего процесса.");
                    }
                    double logicMilliseconds = Stopwatch.GetElapsedTime(logicStarted).TotalMilliseconds;
                    RuntimeProfile.RecordPosition(request.Id, runtime.Location);
                    debug?.Publish(new(false, runtime.Location, runtime.Variables, "Выполнение · " + runtime.Story.Kind));
                    GameCheckpoint? checkpoint = null;
                    try
                    {
                        if (draft == null && request.Command != "pre_menu" && eventText == null)
                        {
                            using var checkpointTiming = RuntimeProfile.Measure("worker.checkpoint", requestId: request.Id);
                            checkpoint = await runtime.CapturePluginCheckpointAsync(request.Command == "checkpoint").ConfigureAwait(false);
                        }
                    }
                    catch (Exception ex) when (request.Command is not ("checkpoint" or "capture"))
                    {
                        Send(new("log", Text: "Сохранение недоступно: " + ex.Message));
                    }
                    var journal = runtime.DialogueJournal;
                    var journalChange = ReferenceEquals(journal, lastJournal) ? null : journal;
                    lastJournal = journal;
                    if (checkpoint != null) checkpoint = checkpoint with { DialogueJournal = null };
                    FlushStartup(request.Id);
                    Send(new("result", request.Id, Text: eventText, Snapshot: new(runtime.WindowSettings, runtime.DisplayStory, runtime.Visuals, runtime.Location, runtime.Variables, runtime.TransitionInProgress, logicMilliseconds, runtime.PluginScreens, runtime.CurrentDialogueSpeed), Checkpoint: checkpoint, InputHandled: inputHandled, DialogueJournal: journalChange));
                }
                catch (Exception ex)
                {
                    FlushStartup(request.Id);
                    Send(new("error", request.Id,
                    Snapshot: runtime == null ? null : new(runtime.WindowSettings, runtime.DisplayStory, runtime.Visuals, runtime.Location, runtime.Variables, runtime.TransitionInProgress),
                    Error: ex.Message, ErrorType: ex.GetType().Name, Report: GameErrorReport.TryGet(ex)));
                }
            }
            if (runtime != null) await runtime.DisposeAsync().ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex)
        {
            Send(new("fatal", Error: ex.Message));
            return 1;
        }
    }

    private static async Task<int> SeekPreviewAsync(LuaRuntime runtime, PreviewSeek seek)
    {
        int limit = Math.Clamp(seek.MaximumSteps, 0, 2000);
        for (int i = 0; i < limit; i++)
        {
            var story = runtime.Story;
            if (story.Completed || story.Kind is "choice" or "input" ||
                (seek.NextText ? story.Kind is not ("preview" or "wait") : seek.Matches(runtime.Location))) return i;
            if (story.Kind == "wait" || story.NeedsTick && !story.CanAdvance)
                await runtime.TickAsync(Math.Clamp(story.RemainingSeconds ?? 1, .001, 60)).ConfigureAwait(false);
            else await runtime.AdvanceAsync().ConfigureAwait(false);
        }
        throw new InvalidDataException("Предпросмотр остановлен после 2000 шагов. Выберите более ранний сегмент или проверьте цикл.");
    }
}
