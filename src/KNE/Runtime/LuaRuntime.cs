// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using NLua;

using static KNE.LuaValues;

namespace KNE;

/// <summary>Owns a Lua state used only by serialized background operations.</summary>
public sealed partial class LuaRuntime : IGameSession
{
    /// <summary>The loaded game model exposed to trusted extensions.</summary>
    public ProjectInfo Project => project;
    private readonly ProjectInfo project;
    private readonly Action<string> output;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly object stateLock = new();
    private readonly LuaStoryExecutor executor;
    private LuaMachine? lua => executor.Machine;
    private LuaMachine? openingVm;
    private readonly LuaExecutionBudget budget = new();
    private CancellationToken executionToken => budget.Token;
    private bool initialized;
    private bool stopping;
    private Task? disposal;
    private RuntimeWindowSettings windowSettings;
    private readonly bool interactive;
    private readonly bool pluginsEnabled;
    private StoryFrame story = StoryFrame.Empty;
    private SceneVisuals visuals = SceneVisuals.Empty;
    private readonly StoryHistory history;
    private bool replaying => history.IsReplaying;
    private int seed = Random.Shared.Next(1, int.MaxValue);
    private StoryProgram? program;
    private ProjectProgramSource? source;
    private ProjectProgramSource Source => source ??= new(project, editorSource, preview, pluginsEnabled, UseLoadedProjectFiles);
    internal bool UseLoadedProjectFiles { get; init; }
    private FrameIdentity? currentScriptFrame;
    private readonly bool preview;
    private readonly EditorPreviewSource? editorSource;
    private readonly Action<JsonElement>? variablesUpdated;
    private readonly RuntimeDebugger? debugger;
    private JsonElement variables = JsonSerializer.SerializeToElement(new { Globals = new { }, Frames = new { } });
    private PreviewLocation? location;
    private long nextVariablesAt;
    private bool collectingCommandVariables;
    private bool transitionPending;
    private (string? File, int? Line, string Trace, string Problem, FrameIdentity? Frame)? scriptFailure;
    private bool pluginFailureCaptured;
    private bool pluginOperationFailed;
    public TimeSpan ExecutionLimit { get; }
    internal bool SendCommandVariablesSeparately { get; init; } = true;

    public LuaRuntime(ProjectInfo project, Action<string> output, TimeSpan? executionLimit = null, bool interactive = false, bool preview = false,
        EditorPreviewSource? editorSource = null, Action<JsonElement>? variablesUpdated = null, bool? pluginsEnabled = null, RuntimeDebugger? debugger = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(output);
        executor = new LuaStoryExecutor(budget, () => StartCore(), () => FrameSignature(Story), ExecuteTurn,
            (operation, arguments) =>
            {
                var result = CallSystem(new(operation, arguments));
                return new(operation, arguments, result.Value, result.Error);
            }, DisposePlugins);
        history = new StoryHistory(executor);
        this.project = project;
        this.output = output;
        this.interactive = interactive;
        this.pluginsEnabled = (pluginsEnabled ?? EngineLaunch.PluginsEnabled) && project.Engine.Security.AllowPlugins;
        this.preview = preview;
        this.editorSource = editorSource;
        if (editorSource?.Seed is { } previewSeed) seed = previewSeed;
        this.variablesUpdated = variablesUpdated;
        this.debugger = debugger;
        ExecutionLimit = executionLimit ?? TimeSpan.FromSeconds(project.Engine.Game.ExecutionTimeoutSeconds);
        if (ExecutionLimit <= TimeSpan.Zero || ExecutionLimit > TimeSpan.FromHours(1))
            throw new ArgumentOutOfRangeException(nameof(executionLimit));
        windowSettings = project.Engine.RuntimeDefaults(project.Title);
    }

    public RuntimeWindowSettings WindowSettings
    {
        get { lock (stateLock) return windowSettings; }
    }

    public StoryFrame Story { get { lock (stateLock) return story; } }
    public SceneVisuals Visuals { get { lock (stateLock) return visuals; } }
    public PreviewLocation? Location { get { lock (stateLock) return location; } }
    public bool PreviewPaused => Story.Kind == "preview";
    public JsonElement Variables { get { lock (stateLock) return variables; } }
    public bool TransitionInProgress { get { lock (stateLock) return transitionPending; } }

    public Task StartAsync(CancellationToken cancellationToken = default) => RunAsync(history.Start, cancellationToken, "Запуск игры");

    private bool entryStarted;

    internal ProjectOpening InspectOpening(bool warmVm, StartupTrace? trace)
    {
        ProjectOpening Describe()
        {
            using var disk = trace?.Stage("Диск · чтение сценариев и точек входа");
            return Source.Inspect();
        }

        if (!warmVm || initialized || openingVm != null) return Describe();
        ProjectOpening? opening = null;
        try
        {
            // A clean native state can be created while the disk catalog loads.
            // Keep it in this worker until preparation, after the permission check.
            Parallel.Invoke(() => opening = Describe(), () => openingVm = CreateVm(trace));
        }
        catch (AggregateException error) when (error.InnerExceptions.Count == 1)
        {
            ExceptionDispatchInfo.Capture(error.InnerException!).Throw();
        }
        return opening!;
    }

    internal Task PrepareOpeningAsync(CancellationToken token = default, StartupTrace? trace = null) =>
        RunAsync(() => InitializeCore(prepareScenes: true, trace), token, "Инициализация проекта");

    private void InitializeCore(bool prepareScenes, StartupTrace? trace = null)
    {
        if (initialized) return;
        if (!replaying) initialDialogueSpeed = playerDialogueSpeed;
        currentDialogueSpeed = initialDialogueSpeed;
        transitionPending = false;
        nextVariablesAt = 0;
        lock (stateLock) { location = null; dialogueJournal = new(); lastJournalPresentation = 0; }
        var (next, prepared) = PrepareLuaAndProgram(prepareScenes && UseLoadedProjectFiles, trace);
        InitializeVm(next, prepared, prepareScenes, trace);
    }

    private void InitializeVm(LuaMachine next, StoryProgram program, bool prepareScenes, StartupTrace? trace)
    {
        executor.Replace(next);
        var lua = next;
        this.program = program;
        shaderTargets.Clear();
        using var phases = new StartupPhases(trace);
        phases.Begin("NLua · привязка .NET-вызовов");
        InitializeSceneSettings();
        lock (stateLock) windowSettings = project.Engine.RuntimeDefaults(project.Title);
        lua.BindScript(
            new(RecordScriptError, RecordScriptContext, ReceiveVariables, ShouldPublishVariables,
                ErrorSnapshotNeeded, SuspendFlowError, RestoreFlowError),
            new(DebugShouldPause, DebugWait),
            new(PrintToUI, ShouldStop, SceneCodeForLua, InvokeScriptApi, TransitionPending, ValidateEndAction,
                SubsystemCodeForLua, ValidateTriggerForLua, TriggerMatchesForLua, TriggerOnceForLua, ShaderSourceForLua),
            project.Engine.Security.Restricted);
        lua["kne_debug_enabled"] = debugger != null;
        lua["project_dir"] = project.Path;
        lua["project_language"] = project.Configuration.Metadata?.DefaultLanguage ?? "ru";
        lua["kne_interactive"] = interactive;
        lua["kne_editor"] = program.StepCommands;
        lua["kne_scene_test"] = program.SceneTest;
        lua["kne_seed"] = seed;
        lua["kne_max_async_tasks"] = project.Engine.Performance.MaxAsyncTasks;
        phases.Begin("Lua · загрузка встроенного API сценариев");
        lua.InstallBase();
        InitializeProjectDiagnostics();
        InitializeProjectLifecycle();
        lua.InstallScheduler();
        InitializeLogic();
        InitializeSystem();
        lua.DoString("kne_diagnostics_baseline()", "KNE baseline");
        // Resolve all paths before executing any project code.
        lua.DoString("state = " + StateLiteral(project.Engine.InitialState), "KNE initial state");
        InitializeInlineText();
        phases.Begin("Lua · API подключения плагинов");
        InitializePlugins();
        lua.InstallShaders();
        phases.Begin("Lua · API реплик и ввода");
        InitializeNarrative();
        InitializeTextInput();
        InitializeChoices();
        lua["package.path"] = program.ModulePath + lua["package.path"];
        phases.Begin("Lua · регистрация API плагинов");
        InitializePluginApi(phases);
        phases.Begin("Lua · регистрация точек входа сцен");
        InstallHook();
        lua.DeclareSceneFunctions(program, executionToken);
        phases.Begin("Lua · выполнение скриптов в порядке init");
        lua.InitializeScripts(program, (script, run) =>
        {
            using var init = phases.Children?.Stage("Скрипт «" + script + "»");
            initScriptTrace = init?.Children;
            try { run(); }
            finally { initScriptTrace = null; }
        });
        if (prepareScenes)
        {
            phases.Begin("Lua · предварительная компиляция сцен");
            lua.Preload(program, executionToken);
        }
        initialized = true;
    }

    private (LuaMachine Vm, StoryProgram Program) PrepareLuaAndProgram(bool parallelStartup, StartupTrace? trace)
    {
        if (openingVm is { } inspected)
        {
            var inspectedProgram = Source.Prepare(trace);
            openingVm = null;
            return (inspected, inspectedProgram);
        }

        if (!parallelStartup)
        {
            var direct = Source.Prepare(trace);
            return (CreateVm(trace), direct);
        }

        // Preparing sources and creating the VM are independent. Ownership transfers
        // only after both succeed, so a failed scan cannot leak the native state.
        LuaMachine? vm = null;
        StoryProgram? prepared = null;
        try { Parallel.Invoke(() => prepared = Source.Prepare(trace), () => vm = CreateVm(trace)); }
        catch (AggregateException error)
        {
            vm?.Dispose();
            if (error.InnerExceptions.Count == 1) ExceptionDispatchInfo.Capture(error.InnerException!).Throw();
            throw;
        }
        return (vm!, prepared!);
    }

    private static LuaMachine CreateVm(StartupTrace? trace)
    {
        using var library = trace?.Stage("NLua / KeraLua · Lua 5.4");
        return LuaMachine.Create(library == null ? null : name => library.Children.Stage(name));
    }

    private void StartCore(bool bootstrapOnly = false, bool preMenu = false)
    {
        if (entryStarted) throw new InvalidOperationException("Игра уже запущена.");
        InitializeCore(prepareScenes: false);
        if (bootstrapOnly) return;
        if (lua!.Start(program!, preMenu, interactive, entry => PublishPluginEvent("on_scene_start", new { Scene = entry })))
            ResumeStory(null);
        entryStarted = true;
    }

    /// <summary>Canonicalizes a project scene path for the coroutine scheduler's per-session cache.</summary>
    public string ResolveScenePath(string relative) => Source.ResolveScenePath(relative);

    /// <summary>Reads a validated scene, compiling a graph into the same Lua API as manual code.</summary>
    public string ReadSceneCode(string relative) =>
        program?.Source.SceneCode(relative) ?? Source.ReadStandalone(relative);

    // NLua managed exceptions do not reliably cross coroutine.resume. Return errors as data;
    // the Lua scheduler raises them in the active coroutine instead.
    /// <summary>Returns scene source and error text for the Lua coroutine bridge.</summary>
    public string[] SceneCodeForLua(string relative)
    {
        try { return [ReadSceneCode(relative), ""]; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
        { return ["", ex.Message]; }
    }

    public Task ProcessCommandAsync(string command, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        return RunAsync(() =>
        {
            if (!initialized || lua == null) throw new InvalidOperationException("Игра ещё не запущена.");
            InstallHook();
            using var function = lua["process_command"] as LuaFunction
                ?? throw new InvalidOperationException("Скрипт не объявляет process_command(command).");
            history.Execute("command", command: command);
        }, cancellationToken, "Команда отладки");
    }

    public Task AdvanceAsync(CancellationToken cancellationToken = default) => RunAsync(() =>
    {
        if (!initialized || !Story.CanAdvance) throw new InvalidOperationException("Сейчас нельзя продолжить реплику или пропустить ожидание.");
        InstallHook();
        history.Execute("advance");
    }, cancellationToken, "Продолжение сценария");

    public Task ChooseAsync(int option, CancellationToken cancellationToken = default) => RunAsync(() =>
    {
        if (!initialized || Story.Kind != "choice") throw new InvalidOperationException("Сценарий не ожидает выбора.");
        if (option < 1 || option > Story.Options.Count) throw new ArgumentOutOfRangeException(nameof(option));
        if (!IsChoiceEnabled(Story, option)) throw new InvalidOperationException("Этот вариант выбора заблокирован.");
        InstallHook();
        history.Execute("choose", option);
    }, cancellationToken, "Выбор ответа");

    public Task TickAsync(double seconds, CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(seconds) || seconds <= 0 || seconds > 60) throw new ArgumentOutOfRangeException(nameof(seconds));
        return RunAsync(() =>
        {
            if (!initialized || !Story.NeedsTick) return;
            InstallHook();
            history.Execute("tick", command: seconds.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        }, cancellationToken, "Фоновая ветка сценария");
    }

    private void ResumeStory(object? answer, double seconds = 0, bool tick = false, string? signal = null)
    {
        // CPU ticks do not consume a modal. Only resuming the script can
        // change its request. The client suspends ticks until dismissal.
        requestedScreen = null;
        var frame = lua!.Resume(DecodeFrame, answer, seconds, tick, signal);

        StoryFrame DecodeFrame(LuaStoryEvent item, LuaTable? value)
        {
            if (value == null)
                return new StoryFrame("completed", "", item.EndAction == "menu" ? "" : "История завершена.", Array.Empty<string>())
                { EndAction = item.EndAction, EndScreen = item.EndScreen };

            string kind = item.Kind;
            lock (stateLock) location = new PreviewLocation(item.File, item.Line, item.Node, item.FunctionLine);
            var frame = kind == "preview" ? Story with { Kind = "preview", Options = Array.Empty<string>() } :
                new StoryFrame(kind, item.Speaker, item.Text, item.Options);
            if (kind != "preview") frame = ReadNarrativeFrame(frame, value);
            frame = ReadInputFrame(frame, value);
            frame = ReadChoiceFrame(frame, value);
            frame = frame with { Triggers = ReadTriggers(value), HasBackgroundTasks = value["background"] as bool? == true,
                WaitForKey = value["wait_for_key"] as bool? == true,
                Identity = program?.Source.ResolveFrame(Location!.File, Location.Line, Location.NodeId, Location.FunctionLine, value["key"] as string) };
            frame = LocalizeFrame(frame, value);
            if (kind is "dialogue" or "choice" && !tick) PrintToUI(frame.Speaker.Length == 0 ? frame.Text : frame.Speaker + ": " + frame.Text);
            return frame;
        }

        lock (stateLock)
        {
            var visible = frame.Localized ?? frame;
            var previous = story.Localized ?? story;
            bool sameLine = visible.PresentationId != 0 && visible.PresentationId == lastJournalPresentation;
            if (frame.Kind == "dialogue" && (!sameLine || visible.Text != previous.Text || visible.Speaker != previous.Speaker))
            {
                string text = InlineText.Parse(visible.Text).Text;
                dialogueJournal.Record(InlineText.Parse(visible.Speaker).Text, text, choice: false, sameLine);
                if (text.Length > 0) lastJournalPresentation = visible.PresentationId;
            }
            story = frame;
        }
    }

    public Task<GameCheckpoint> GetCheckpointAsync(CancellationToken cancellationToken = default) => CapturePluginCheckpointAsync(true, cancellationToken);
    public Task<GameCheckpoint> CaptureCheckpointAsync(CancellationToken cancellationToken = default) => CapturePluginCheckpointAsync(false, cancellationToken);

    internal async Task<GameCheckpoint> CapturePluginCheckpointAsync(bool saving, CancellationToken cancellationToken = default)
    {
        GameCheckpoint? checkpoint = null;
        // A recovery checkpoint reads the state already published by the story command.
        // An explicit save can run plugin code and still needs a fresh variable snapshot.
        await RunAsync(() => checkpoint = CaptureCheckpoint(saving), cancellationToken,
            refreshVariables: saving).ConfigureAwait(false);
        return checkpoint!;
    }
    private GameCheckpoint CaptureCheckpoint(bool saving)
    {
        if (!initialized || !interactive) throw new InvalidOperationException("Нет запущенной интерактивной сцены.");
        if (saving && Visuals.Scene?.Settings.AllowSaves == false) throw new InvalidOperationException("Сохранения в этой сцене запрещены.");
        if (history.Count > StoryHistory.MaximumActions) throw new InvalidDataException("История игры слишком длинная для сохранения.");
        using var table = lua!["state"] as LuaTable ?? throw new InvalidDataException("state должен оставаться таблицей.");
        if (saving) PublishPluginEvent("on_save");
        JsonElement state = JsonSerializer.SerializeToElement(ReadState(table, 0));
        var journal = DialogueJournal;
        var point = new GameCheckpoint(1, StandalonePlayer.SaveIdentity(project.Path), program!.Fingerprint, seed, history.Snapshot(), Story, state)
        {
            Lists = CaptureLists(),
            SystemResults = history.SystemResults(),
            PlayedSeconds = PlayedSeconds,
            InitialDialogueSpeed = initialDialogueSpeed,
            DialoguePosition = journal.Position,
            DialogueJournal = journal
        };
        return gameExtensions == null ? point :
            gameExtensions.CaptureCheckpointAsync(point,executionToken).GetAwaiter().GetResult();
    }

    public Task RestoreAsync(GameCheckpoint checkpoint, CancellationToken cancellationToken = default) => RunAsync(() =>
    {
        if (checkpoint.Version != 1 || !StandalonePlayer.SaveIdentity(project.Path).Equals(checkpoint.ProjectPath, StringComparison.OrdinalIgnoreCase) ||
            checkpoint.Fingerprint != Source.CurrentFingerprint() || checkpoint.History == null || checkpoint.History.Count > StoryHistory.MaximumActions ||
            checkpoint.State.ValueKind != JsonValueKind.Object || checkpoint.Lists is { ValueKind: not JsonValueKind.Object })
            throw new InvalidDataException("Сохранение относится к другому проекту или сценарии изменились.");
        if (checkpoint.Lists is { } savedLists)
            SessionStateRules.ValidateLists(savedLists);
        checkpoint.DialogueJournal?.Validate();
        ValidateSystemReplay(checkpoint);
        initialDialogueSpeed = checkpoint.InitialDialogueSpeed is { } speed ? DialogueSpeed.Validate(speed) : null;
        initialized = false;
        entryStarted = false;
        // Drop the complete revision, including generated lines, before replaying from disk.
        program = null;
        source = null;
        seed = checkpoint.Seed;
        lock (stateLock) { visuals = SceneVisuals.Empty; story = StoryFrame.Empty; }
        int? replayedPlayerSpeed = history.Replay(checkpoint.History, checkpoint.SystemResults,
            FrameSignature(checkpoint.Frame), initialDialogueSpeed, () =>
        {
            var restored = checkpoint.State;
            if (gameExtensions != null)
            {
                // The worker retains disabled IDs. Keep this reserved section
                // out of Lua state so Lua table conversion cannot alter JSON.
                gameExtensions.RestoreSnapshotsAsync(checkpoint,true,executionToken).GetAwaiter().GetResult();
                restored = JsonSerializer.SerializeToElement(restored.EnumerateObject()
                    .Where(p => p.Name != ExtensionSnapshot.Key).ToDictionary(p => p.Name, p => p.Value));
                requestedScreen = null;
            }
            lua!.DoString("for k in pairs(state) do state[k] = nil end; local restored = " + StateLiteral(restored) + "; for k,v in pairs(restored) do state[k] = v end", "KNE restore state");
            if (checkpoint.Lists is { } lists) lua.DoString("kne_list_restore(" + StateLiteral(lists) + ")", "KNE restore lists");
            if (checkpoint.DialogueJournal is { } journal)
                lock (stateLock)
                {
                    dialogueJournal.Restore(journal);
                    lastJournalPresentation = story.Kind == "dialogue" ? story.PresentationId : 0;
                }
            PlayedSeconds = checkpoint.PlayedSeconds;
            lock (stateLock) visuals = visuals with
            {
                Sound = null,
                AudioChannels = visuals.AudioChannels.Select(channel => channel.Channel is "sfx" or "voice" && !channel.Loop ? channel with { Path = null } : channel).ToArray()
            };
        }, executionToken);
        if (playerDialogueSpeed is int preferred && preferred != replayedPlayerSpeed) ApplyPlayerDialogueSpeed(preferred);
        if (pluginHost != null && gameExtensions == null) { using var context = new PluginContext(this); pluginHost.Api.RestoreScreens(context); }
        PublishPluginEvent("on_load");
        DrainNamedSaves(write: false);
    }, cancellationToken, "Загрузка сохранения");

    // Presentation identities may be assigned/reused after an edit; version-1 saves compare the original visible fields.
    private static string FrameSignature(StoryFrame frame)
    {
        var text = frame.EndAction == "menu" ? "История завершена." : frame.Text;
        string original = JsonSerializer.Serialize(new { frame.Kind, frame.Speaker, Text = text, frame.Options, frame.Completed });
        if (frame.WaitForKey) original += "|inline-key";
        if (frame.Kind == "choice" && frame.ChoicePlacement is { } placement) original += "|choice-" + placement;
        if (frame.Kind == "choice" && frame.ChoiceTextAlignment is { } alignment) original += "|choice-text-" + alignment;
        if (frame.Character is null && frame.TextEffect is null && frame.RemainingSeconds is null && frame.IsSkippable && frame.EraseProgress == 0 && frame.Input is null && frame.ChoiceOptions is null && frame.ChoiceTimer is null && frame.VisibleSuffix is null && frame.VisiblePrefix is null) return original;
        string narrative = original + JsonSerializer.Serialize(new { frame.Character, frame.TextEffect, frame.RemainingSeconds, frame.IsSkippable, frame.EraseProgress });
        if (frame.Input != null) narrative += JsonSerializer.Serialize(new { frame.Input, frame.InputFeedback });
        if (frame.VisibleSuffix != null) narrative += JsonSerializer.Serialize(frame.VisibleSuffix);
        if (frame.VisiblePrefix != null) narrative += JsonSerializer.Serialize(frame.VisiblePrefix);
        return frame.ChoiceOptions is null && frame.ChoiceTimer is null ? narrative : narrative + JsonSerializer.Serialize(new { frame.ChoiceOptions, frame.ChoiceTimer });
    }

    private async Task RunAsync(Action action, CancellationToken cancellationToken, string operation = "Выполнение сценария",
        bool refreshVariables = true)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        await gate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            lock (stateLock)
            {
                ObjectDisposedException.ThrowIf(stopping, this);
                budget.Begin(ExecutionLimit, linked.Token);
                scriptFailure = null;
                pluginFailureCaptured = false;
                pluginOperationFailed = false;
                currentScriptFrame = null;
            }
            await Task.Run(() =>
            {
                using (RuntimeProfile.Measure(refreshVariables ? "lua.execute" : "lua.state.read")) action();
                if (!replaying) DrainNamedSaves(write: editorSource == null);
                if (refreshVariables && lua != null)
                {
                    using var timing = RuntimeProfile.Measure("lua.variables");
                    collectingCommandVariables = !SendCommandVariablesSeparately;
                    try { lua.DoString("kne_publish_variables()", "KNE variable snapshot"); }
                    finally { collectingCommandVariables = false; }
                }
            }, linked.Token).ConfigureAwait(false);
            budget.Check();
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ShouldStop())
        {
            var timeout = budget.TranslateStop(ex);
            AttachScriptReport(timeout, operation);
            throw timeout;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && (ex is NLua.Exceptions.LuaScriptException or PluginFailureException || scriptFailure != null))
        {
            AttachScriptReport(ex, operation);
            throw;
        }
        finally { gate.Release(); }
    }

    private void Register(string method, string name) =>
        lua!.Register(this, method, name, project.Engine.Security.Restricted);

    private void AttachScriptReport(Exception error, string operation)
    {
        var report = GameErrorReport.Create(project, error, operation);
        report = report with { TransitionFailure = transitionPending, PluginFailure = report.PluginFailure || pluginOperationFailed };
        if (scriptFailure is { } failure)
            report = report with { File = failure.File, Line = failure.Line, Details = failure.Trace + "\n\n" + error,
                Frame = failure.Frame ?? program?.Source.ResolveFrame(failure.File, failure.Line) };
        GameErrorReport.Attach(error, report);
    }

    /// <summary>Captures the original failing Lua frame before coroutine unwinding loses its stack.</summary>
    public void RecordScriptError(string source, int line, string trace, string problem)
    {
        if (pluginFailureCaptured && scriptFailure is { } pluginFailure && problem.EndsWith(pluginFailure.Problem, StringComparison.Ordinal)) return;
        pluginFailureCaptured = false;
        if (scriptFailure is { } previous && previous.Problem == problem) return;
        string? file = string.IsNullOrEmpty(source) ? null : source.Replace('\\', '/');
        if (file != null && Path.IsPathRooted(file))
        {
            string relative = Path.GetRelativePath(project.Path, file);
            if (!relative.StartsWith("..", StringComparison.Ordinal)) file = relative.Replace('\\', '/');
        }
        scriptFailure = (file, line > 0 ? line : null, trace, problem, currentScriptFrame);
    }

    /// <summary>Captures the actual failing coroutine's command before Lua unwinds it.</summary>
    public void RecordScriptContext(string file, int line, int functionLine, string node, string key) =>
        currentScriptFrame = program?.Source.ResolveFrame(file, line, node.Length == 0 ? null : node, functionLine, key);

    /// <summary>Returns managed API validation failures as data so Lua raises them in the calling script frame.</summary>
    public string InvokeScriptApi(string name, LuaTable arguments)
    {
        using var ownedArguments = arguments;
        string? Text(int index, bool optional = false)
        {
            object? value = arguments[index];
            if (value == null && optional) return null;
            return value as string ?? throw new ArgumentException(name + ": аргумент " + index + " должен быть строкой.");
        }
        int Number(int index)
        {
            object? value = arguments[index];
            if (value is not (double or long or int)) throw new ArgumentException(name + ": аргумент " + index + " должен быть целым числом.");
            double number = Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
            if (!double.IsFinite(number) || number != Math.Truncate(number) || number < int.MinValue || number > int.MaxValue)
                throw new ArgumentException(name + ": аргумент " + index + " должен быть целым числом.");
            return (int)number;
        }
        try
        {
            switch (name)
            {
                case "show_fps":
                    if (arguments[1] is not bool fpsVisible)
                        throw new ArgumentException("show_fps: укажите true или false.");
                    lock (stateLock) visuals = visuals with { FpsVisible = fpsVisible };
                    break;
                case "show_input":
                    if (arguments[1] is not bool inputVisible)
                        throw new ArgumentException("Укажите true или false.");
                    lock (stateLock) visuals = visuals with { InputVisible = inputVisible };
                    break;
                case "watermark": SetWatermark(Text(1)!, Text(2, true) ?? "top_right", arguments[3]); break;
                case "global_timer": SetGlobalTimer(Text(1)!, Text(2, true) ?? "HH:mm:ss", arguments[3]); break;
                case "connect_font": ConnectFont(Text(1)!, Text(2)!); break;
                case "apply_shader": SetShader(Text(1)!, arguments[2] is not false, Text(3, true), Text(4, true), Text(5, true) ?? "startup"); break;
                case "clear_layer_shaders": RemoveShaders(Text(1)!, Text(2)!, arguments[3] is true, Text(4, true) ?? "startup"); break;
                case "clear_shaders": RemoveShaders(null, "", arguments[1] is true, Text(2, true) ?? "startup"); break;
                case "set_window_title": SetWindowTitle(ResolveLocalizedInline(GameTextCategory.Other, Text(1)!).Text); break;
                case "set_window_size": SetWindowSize(Number(1), Number(2)); break;
                case "set_bg_color": SetBgColor(Text(1)!); break;
                case "background": SetBackground(Text(1, optional: true)); break;
                case "show_character": ShowCharacter(Text(1)!, Text(2, optional: true) ?? "center"); break;
                case "hide_character": HideCharacter(); break;
                case "play_music":
                    object? loop = arguments[2];
                    if (loop is not (null or bool)) throw new ArgumentException("play_music: второй аргумент должен быть true/false.");
                    PlayMusic(Text(1)!, loop as bool? ?? true); break;
                case "stop_music": StopMusic(); break;
                case "play_sound": PlaySound(Text(1)!); break;
                default:
                    if (TryInvokeUi(name, arguments, out string uiProblem)) return uiProblem;
                    if (!TryInvokeEffect(name, arguments, out string problem)) throw new ArgumentException("Неизвестная команда игры: " + name);
                    return problem;
            }
            return "";
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or FormatException or UnauthorizedAccessException or InvalidDataException)
        { return name + ": " + ex.Message; }
    }

    private void InstallHook() => lua!.InstallHook();

    public bool DebugShouldPause(string file, int line, string node) => !replaying && debugger?.ShouldPause(file, line, node) == true;
    public void DebugWait(string file, int line, string node)
    {
        if (debugger == null) return;
        budget.ExcludeWait(debugger.Wait(new(file, line, node.Length == 0 ? null : node), Variables, executionToken));
    }

    public bool ShouldStop() => budget.ShouldStop();
    public bool ShouldPublishVariables()
    {
        long now = Stopwatch.GetTimestamp();
        if (now < nextVariablesAt) return false;
        nextVariablesAt = now + Stopwatch.Frequency / 10;
        return true;
    }
    public void TransitionPending(bool pending)
    {
        JsonElement value;
        lock (stateLock)
        {
            if (transitionPending == pending) return;
            transitionPending = pending;
            value = variables;
        }
        if (!replaying) variablesUpdated?.Invoke(value);
    }
    public bool ErrorSnapshotNeeded(string problem) => !(pluginFailureCaptured && scriptFailure is { } failure && problem.EndsWith(failure.Problem, StringComparison.Ordinal)) && (scriptFailure == null || scriptFailure.Value.Problem != problem);

    /// <summary>Validates an engine-owned end screen without changing the visible scene.</summary>
    public string ValidateEndAction(string action, string? screen)
    {
        if (action != "screen") return "";
        try { project.Engine.Screens.ResolveReference(screen ?? ""); return ""; }
        catch (ArgumentException error) { return error.Message; }
    }

    public void ReceiveVariables(LuaTable snapshot)
    {
        using (snapshot)
        {
            var value = JsonSerializer.SerializeToElement(ReadDiagnostics(snapshot));
            lock (stateLock) variables = value;
            // The final snapshot travels with the command result. Keep periodic updates
            // while Lua runs and transition notifications for the host's recovery state.
            if (!replaying && !collectingCommandVariables) variablesUpdated?.Invoke(value);
        }
    }

    private static Dictionary<string, object?> ReadDiagnostics(LuaTable table)
    {
        var result = new Dictionary<string, object?>();
        foreach (KeyValuePair<object, object> entry in table)
        {
            if (entry.Key is not string key) continue;
            if (entry.Value is LuaTable nested)
            {
                using (nested) result[key] = ReadDiagnostics(nested);
            }
            else if (entry.Value is null or bool or string or long or int or double) result[key] = entry.Value;
        }
        return result;
    }
    public void PrintToUI(string text) { if (!replaying) output(text); }

    public void SetWindowTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        lock (stateLock) windowSettings = windowSettings with { Title = title };
    }

    public void SetBackground(string? relative)
    {
        string? path = relative == null ? null : ResourcePaths.Resolve(project.Path, relative);
        lock (stateLock) visuals = visuals with { Background = path, BackgroundsCleared = false };
    }

    public void ShowCharacter(string relative, string position = "center")
    {
        if (position is not ("left" or "center" or "right")) throw new ArgumentException("Позиция: left, center или right.", nameof(position));
        string path = ResourcePaths.Resolve(project.Path, relative);
        lock (stateLock) visuals = visuals with { Character = path, Position = position };
    }

    public void HideCharacter() { lock (stateLock) visuals = visuals with { Character = null }; }

    public void PlayMusic(string relative, bool loop = true)
    {
        string path = ResourcePaths.Resolve(project.Path, relative, audio: true);
        lock (stateLock) visuals = visuals with { Music = path, LoopMusic = loop, MusicVersion = visuals.MusicVersion + 1 };
        UpdateAudio("music", current => current with { Path = path, Loop = loop, Version = current.Version + 1 });
    }

    public void StopMusic()
    {
        lock (stateLock) visuals = visuals with { Music = null, MusicVersion = visuals.MusicVersion + 1 };
        UpdateAudio("music", current => current with { Path = null, Version = current.Version + 1 });
    }

    public void PlaySound(string relative)
    {
        string path = ResourcePaths.Resolve(project.Path, relative, audio: true);
        lock (stateLock) visuals = visuals with { Sound = path, SoundVersion = visuals.SoundVersion + 1 };
        UpdateAudio("sfx", current => current with { Path = path, Loop = false, Version = current.Version + 1 });
    }

    public void SetWindowSize(int width, int height)
    {
        if (width is < 320 or > 7680 || height is < 240 or > 4320)
            throw new ArgumentOutOfRangeException(nameof(width), "Размер окна должен быть от 320×240 до 7680×4320.");
        lock (stateLock) windowSettings = windowSettings with { Width = width, Height = height };
    }

    public void SetBgColor(string color)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(color);
        // Color conversion takes place on the UI thread; validate here as well.
        _ = System.Windows.Media.ColorConverter.ConvertFromString(color)
            ?? throw new ArgumentException("Некорректный цвет.", nameof(color));
        lock (stateLock) windowSettings = windowSettings with { Background = color };
    }

    public ValueTask DisposeAsync()
    {
        lock (stateLock)
        {
            if (disposal != null) return new ValueTask(disposal);
            stopping = true;
            lifetime.Cancel();
            disposal = DisposeCoreAsync();
            return new ValueTask(disposal);
        }
    }

    private async Task DisposeCoreAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            try { executor.Dispose(); }
            finally
            {
                openingVm?.Dispose();
                openingVm = null;
                lifetime.Dispose();
            }
        }
        finally { gate.Release(); }
    }
}
