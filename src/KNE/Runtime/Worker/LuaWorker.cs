// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace KNE;

internal static class LuaWorker
{
    public static async Task<int> RunAsync(string projectPath, string? scenePath = null, bool preview = false)
    {
        using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        var server = new WorkerServer(input, output,
            message => RuntimeProfile.Enabled ? RuntimeProfile.Measure("worker.serialize", message.Type, requestId: message.Id) : null,
            (message, payload) => RuntimeProfile.Enabled ? RuntimeProfile.MeasureMessage(message.Type, message.Id, payload) : null,
            request => RuntimeProfile.Enabled ? RuntimeProfile.Measure("worker.request", request.Command, requestId: request.Id) : null);
        try
        {
            if (await server.ReadRequestAsync().ConfigureAwait(false) is not { } first) return 0;
            StartupTrace? CreateTrace(bool enabled) => enabled ? new StartupTrace(server.RecordTiming) : null;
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
            using var debug = WorkerDebugConnection.Connect(paused => server.Send(new(paused ? "debug_paused" : "debug_running")));
            StartupTrace? activeStartup = null;
            async Task<SystemReply> CallHostAsync(SystemCall call, CancellationToken token)
            {
                using var timing = RuntimeProfile.Measure("worker.host.wait", requestId: server.ActiveId);
                using var exchange = activeStartup?.Stage("IPC · вызов API плеера " + call.Operation);
                return await server.CallHostAsync(call, token).ConfigureAwait(false);
            }
            bool publishingSeek = false;
            async Task<WorkerMessage> ExecuteAsync(WorkerRequest request)
            {
                if (runtime == null)
                {
                    draft = request.EditorSource;
                    project.ApplicationPlugins = ApplicationPluginFiles.Normalize(request.ApplicationPlugins);
                    project.PluginSandboxMode = request.PluginSandboxMode == null ? null : PluginSandbox.Normalize(request.PluginSandboxMode);
                    project.DisabledApplicationPlugins = ApplicationPluginFiles.Normalize(request.DisabledApplicationPlugins);
                }
                activeStartup = CreateTrace(request.TraceStartup);
                runtime ??= new LuaRuntime(project, line => server.Send(new("log", Text: line)),
                    TimeSpan.FromHours(1), interactive: true, preview: preview, editorSource: draft,
                    variablesUpdated: value =>
                    {
                        if (!publishingSeek) server.Send(new("variables", server.ActiveId, Snapshot: new(runtime!.WindowSettings, runtime.DisplayStory, runtime.Visuals,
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
                        var opening = runtime.InspectOpening(warmVm: !preview, activeStartup);
                        return new("result", request.Id, Opening: opening);
                    case "prepare_opening":
                        using (var preparation = activeStartup?.Stage("Подготовка Lua и сценариев"))
                            await runtime.PrepareOpeningAsync(trace: preparation?.Children).ConfigureAwait(false);
                        // The warmed VM owns its state. The first playable
                        // frame sends the snapshot when presentation needs it.
                        return new("result", request.Id);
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
                // Keep the preview model out of diagnostics and skip its state lock when tracing is off.
                if (RuntimeProfile.Enabled && runtime.Location is { } position)
                    RuntimeProfile.RecordPosition(request.Id, position.File, position.Line, position.NodeId ?? "");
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
                    server.Send(new("log", Text: "Сохранение недоступно: " + ex.Message));
                }
                var journal = runtime.DialogueJournal;
                if (checkpoint != null) checkpoint = checkpoint with { DialogueJournal = null };
                return new("result", request.Id, Text: eventText,
                    Snapshot: new(runtime.WindowSettings, runtime.DisplayStory, runtime.Visuals, runtime.Location,
                        runtime.Variables, runtime.TransitionInProgress, logicMilliseconds, runtime.PluginScreens, runtime.CurrentDialogueSpeed),
                    Checkpoint: checkpoint, InputHandled: inputHandled, DialogueJournal: journal);
            }

            WorkerMessage Failure(WorkerRequest request, Exception ex) => new("error", request.Id,
                Snapshot: runtime == null ? null : new(runtime.WindowSettings, runtime.DisplayStory, runtime.Visuals,
                    runtime.Location, runtime.Variables, runtime.TransitionInProgress),
                Error: ex.Message, ErrorType: ex.GetType().Name, Report: GameErrorReport.TryGet(ex));

            // Only the child process owns the hard stop when its parent disappears.
            try { await server.RunAsync(first, ExecuteAsync, Failure, Environment.Exit).ConfigureAwait(false); }
            finally { if (runtime != null) await runtime.DisposeAsync().ConfigureAwait(false); }
            return 0;
        }
        catch (Exception ex)
        {
            server.Send(new("fatal", Error: ex.Message));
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
