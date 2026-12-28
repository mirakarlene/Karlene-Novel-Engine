// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace KNE;

// Translate the legacy wire protocol at the host boundary. Ordinary story commands
// share the portable dispatcher. Opening, editor and plugin hooks need host data.
// Only the adapter owns the underlying runtime. Keep checkpoint and display data
// on the direct path to avoid projecting the whole scene twice for every tick.
internal sealed class LuaWorker(ProjectInfo project, WorkerServer server, bool preview,
    WorkerDebugConnection? debug, Func<ProjectInfo, LuaRuntime, Action<string, string>, PluginHost> plugins) : IAsyncDisposable
{
    private static readonly SessionCommand.Start Start = new();
    private static readonly SessionCommand.Advance Advance = new();
    private LuaRuntime? runtime;
    private IRuntimeSession? session;
    private EditorPreviewSource? draft;
    private StartupTrace? activeStartup;
    private bool publishingSeek;

    public ValueTask DisposeAsync() => session?.DisposeAsync() ?? ValueTask.CompletedTask;

    private async Task<SystemReply> CallHostAsync(SystemCall call, CancellationToken token)
    {
        using var timing = RuntimeProfile.Measure("worker.host.wait", requestId: server.ActiveId);
        using var exchange = activeStartup?.Stage("IPC · вызов API плеера " + call.Operation);
        return await server.CallHostAsync(call, token).ConfigureAwait(false);
    }

    internal async Task<WorkerMessage> ExecuteAsync(WorkerRequest request)
    {
        if (runtime == null)
        {
            draft = request.EditorSource;
            project.ApplicationPlugins = ApplicationPluginFiles.Normalize(request.ApplicationPlugins);
            project.PluginSandboxMode = request.PluginSandboxMode == null ? null : PluginSandbox.Normalize(request.PluginSandboxMode);
            project.DisabledApplicationPlugins = ApplicationPluginFiles.Normalize(request.DisabledApplicationPlugins);
#if KNE_LIDARA_HOST
            if (GameExtensionProfile.Matches(project,default))
                GameExtensionProfile.Demand(project,EngineLaunch.PluginsEnabled,default);
#endif
        }
        activeStartup = request.TraceStartup ? new StartupTrace(server.RecordTiming) : null;
        runtime ??= new LuaRuntime(project, line => server.Send(new("log", Text: line)),
            TimeSpan.FromHours(1), interactive: true, preview: preview, editorSource: draft,
            variablesUpdated: value =>
            {
                if (!publishingSeek) server.Send(new("variables", server.ActiveId, Snapshot: new(runtime!.WindowSettings, runtime.DisplayStory, runtime.Visuals,
                    runtime.Location, value, runtime.TransitionInProgress, DialogueSpeed: runtime.CurrentDialogueSpeed)));
            }, debugger: debug?.Debugger)
        {
            CreatePlugins = plugins,
            SystemHost = CallHostAsync,
            SendCommandVariablesSeparately = false,
            // LoadProjectAsync has already indexed this fresh worker's project.
            UseLoadedProjectFiles = true
        };
        session ??= runtime.AsRuntimeSession();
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
                    await session.ExecuteAsync(Start).ConfigureAwait(false);
                break;
            case "pre_menu":
                using (activeStartup?.Stage("Lua · запуск пролога"))
                    await runtime.StartPreMenuAsync().ConfigureAwait(false);
                break;
            case "project_event":
                eventText = await runtime.RunProjectEventAsync(JsonSerializer.Deserialize<ProjectLifecycleEvent>(request.Text!)
                    ?? throw new InvalidDataException("Не указано событие проекта.")).ConfigureAwait(false);
                break;
            case "advance": await session.ExecuteAsync(Advance).ConfigureAwait(false); break;
            case "start_preview":
            case "seek_preview":
                if (draft == null) throw new InvalidOperationException("Поиск фрейма доступен в предпросмотре.");
                var seek = JsonSerializer.Deserialize<PreviewSeek>(request.Text!) ?? throw new InvalidDataException("Нет цели предпросмотра.");
                // Keep source stepping within the worker. Send one snapshot at the next
                // requested stop so the dispatcher is free to handle other editor actions.
                publishingSeek = true;
                try
                {
                    if (request.Command == "start_preview") await session.ExecuteAsync(Start).ConfigureAwait(false);
                    eventText = (await SeekPreviewAsync(runtime, seek).ConfigureAwait(false)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
                finally { publishingSeek = false; }
                break;
            case "choose": await session.ExecuteAsync(new SessionCommand.Choose(request.Option)).ConfigureAwait(false); break;
            case "input": await session.ExecuteAsync(new SessionCommand.Submit(request.Text ?? "", request.Cancel)).ConfigureAwait(false); break;
            case "tick": await session.ExecuteAsync(new SessionCommand.Tick(request.Seconds)).ConfigureAwait(false); break;
            case "trigger": await session.ExecuteAsync(JsonSerializer.Deserialize<SessionCommand.Trigger>(request.Text!, EngineSettings.JsonOptions)!).ConfigureAwait(false); break;
            case "command": await session.ExecuteAsync(new SessionCommand.Process(request.Text!)).ConfigureAwait(false); break;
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

    internal WorkerMessage Failure(WorkerRequest request, Exception ex) => new("error", request.Id,
        Snapshot: runtime == null ? null : new(runtime.WindowSettings, runtime.DisplayStory, runtime.Visuals,
            runtime.Location, runtime.Variables, runtime.TransitionInProgress),
        Error: ex.Message, ErrorType: ex.GetType().Name, Report: GameErrorReport.TryGet(ex));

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
