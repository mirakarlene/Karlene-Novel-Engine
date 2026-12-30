// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KNE.Player.Native;

// Only the worker creates Lua objects. System requests go back to the
// player, which owns consent, storage and the native window.
internal sealed partial class StorySession(GameProject project, Func<SystemCall, Task<SystemReply>> system, RuntimeDebugger? debugger, string? language) : IDisposable, IStoryExecutor
{
    internal ExtensionSession? Extensions { get; init; }
    private Dictionary<string,JsonElement>? restoredExtensions;
    private readonly LuaExecutionBudget budget = new();
    private LuaMachine? machine;
    private StorySnapshot story = StorySnapshot.Empty;
    private int? initialSpeed;
    private PreviewLocation? location;
    private bool reached, seekText;
    internal string? PreviewStatus => project.Draft == null || project.Draft is { Scene: false } && !reached ? null :
        story.Completed ? "Сцена завершена" :
        location is { } at ? at.File + (at.NodeId == null ? $":{at.Line}" : " · блок " + at.NodeId) : project.Draft.File;
    private long journalFrame;
    private int speed;
    private static readonly JsonSerializerOptions Settings = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter() }
    };

    private StoryHistory history = null!;
    private DialogueJournal journal = new();
    private int seed = Random.Shared.Next();

    private JsonElement State()
    {
        using var state = (NLua.LuaTable)machine!["state"];
        return JsonSerializer.SerializeToElement(LuaValues.ReadState(state, 0));
    }

    private RuntimeSnapshot Snapshot() => new(project.Window, story, story.Completed ? SceneSnapshot.Empty : visuals, journal.Snapshot, State());

    private JsonElement CaptureLists()
    {
        var result = new Dictionary<string, object>();
        using var all = (NLua.LuaTable)machine!.DoString("return kne_list_export()", "KNE list capture")[0];
        foreach (KeyValuePair<object, object> pair in all)
        {
            using var list = (NLua.LuaTable)pair.Value;
            object value = LuaValues.ReadState(list, 0, allowArray: true);
            result.Add((string)pair.Key, value is Dictionary<string, object?> empty && empty.Count == 0 ? Array.Empty<object>() : value);
        }
        return JsonSerializer.SerializeToElement(result);
    }

    internal SessionCheckpoint Capture()
    {
        if (story.Kind == "idle" || story.Completed) throw new InvalidOperationException("Нет активной сцены.");
        var state=State();
        if (state.TryGetProperty(ExtensionSnapshot.Key,out _))
            throw new InvalidDataException("Ключ "+ExtensionSnapshot.Key+" зарезервирован для SDK v2.");
        // Keep unavailable module data in the host, never in the script's
        // variable table. Active modules overwrite their own restored values.
        if (restoredExtensions!=null) state=ExtensionSnapshot.Merge(state,restoredExtensions);
        if (Extensions!=null) state=Extensions.CaptureAsync(state).GetAwaiter().GetResult();
        return new(1, project.SaveIdentity, project.Program.Fingerprint, seed, [.. history.Snapshot()], story, state)
        {
            Lists = project.Full ? CaptureLists() : null,
            InitialDialogueSpeed = initialSpeed,
            SystemResults = history.SystemResults() is { } results ? [.. results] : null,
            DialogueJournal = journal.Snapshot, DialoguePosition = journal.Snapshot.Position
        };
    }

    internal RuntimeSnapshot Restore(SessionCheckpoint point)
    {
        if (point.Version != 1 || point.Fingerprint != project.Program.Fingerprint ||
            !string.Equals(project.SaveIdentity, point.ProjectPath, StringComparison.OrdinalIgnoreCase) ||
            point.State.ValueKind != JsonValueKind.Object || point.History.IsDefault ||
            point.Lists is { } lists && (lists.ValueKind != JsonValueKind.Object || !project.Full && lists.EnumerateObject().Any()))
            throw new InvalidDataException("Слот несовместим с этой версией проекта.");
        if (point.Lists is { } saved) SessionStateRules.ValidateLists(saved);
        // Keep host-owned JSON (including arrays and nulls) out of Lua state.
        var scriptState=point.State;
        var savedModules=ExtensionSnapshot.Read(point.State);
        if (point.State.TryGetProperty(ExtensionSnapshot.Key,out _))
        {
            scriptState=JsonSerializer.SerializeToElement(point.State.EnumerateObject()
                .Where(p=>!p.NameEquals(ExtensionSnapshot.Key)).ToDictionary(p=>p.Name,p=>p.Value));
        }
        SessionStateRules.ValidateValue(scriptState);
        initialSpeed = point.InitialDialogueSpeed;
        if (initialSpeed is < 0 or > CommandDefaults.MaximumDialogueSpeed) throw new InvalidDataException("Скорость текста.");
        seed = point.Seed;
        budget.Begin(TimeSpan.FromSeconds(10), default);
        history = new(this);
        // Replay starts before init. Persistent writes and permission requests
        // consume recorded results and must never reach the live host twice.
        history.Replay(point.History, point.SystemResults, StorySignature.For(point.Frame),
            point.InitialDialogueSpeed, () =>
            {
                machine!.DoString("for k in pairs(state) do state[k]=nil end; local saved=" +
                    LuaValues.StateLiteral(scriptState) + "; for k,v in pairs(saved) do state[k]=v end", "KNE restore");
                if (project.Full && point.Lists is { } entries)
                    machine.DoString("kne_list_restore(" + LuaValues.StateLiteral(entries) + ")", "KNE restore lists");
                if (point.DialogueJournal != null) journal.Restore(point.DialogueJournal);
            });
        FinishSaves(false);
        Extensions?.RestoreAsync(point.State).GetAwaiter().GetResult();
        restoredExtensions=savedModules;
        // Effects heard before the checkpoint must not play a second time.
        visuals = visuals with { AudioChannels = [.. visuals.AudioChannels.Where(c => c.Loop || c.Channel == "music")] };
        return Snapshot();
    }

    string IStoryExecutor.FrameSignature => StorySignature.For(story);
    bool IStoryExecutor.TimedOut => budget.ShouldStop();
    void IStoryExecutor.Start()
    {
        if (machine == null) Initialize();
        machine!.Start(project.Program, false, true, _ => { });
        Resume(null);
    }

    internal RuntimeSnapshot Execute(string command, int option, string? text, double seconds, bool cancel = false, int? playerSpeed = null)
    {
        budget.Begin(TimeSpan.FromSeconds(5), default);
        if (playerSpeed is < 0 or > CommandDefaults.MaximumDialogueSpeed) throw new InvalidDataException("Скорость текста.");
        if (command == "prepare_opening" && machine == null)
        {
            initialSpeed = playerSpeed;
            history = new(this);
            Initialize();
        }
        else if (command == "start" && machine != null && (story.Kind == "idle" || story.Completed))
        {
            if (story.Completed || playerSpeed != null && initialSpeed != playerSpeed)
            {
                initialSpeed = playerSpeed;
                history = new(this);
                seed = Random.Shared.Next();
                journal = new();
                Initialize();
            }
            restoredExtensions=null;
            history.Start();
        }
        else if (machine != null)
            ExecuteTurn(command, option, command == "tick" ? seconds.ToString("R", CultureInfo.InvariantCulture) : text, cancel);
        else throw new InvalidDataException("Session not prepared");
        // Seek inside the worker. Intermediate frames need no rendering or IPC.
        // Never invent an answer or skip input while looking for the target.
        if (project.Draft is { Scene: false } target && !reached)
        {
            for (int step = 0; !story.Completed; ++step)
            {
                if (step >= 2000) throw new InvalidDataException("Предпросмотр остановлен после 2000 шагов.");
                if (location is { } here && here.File.Replace('\\', '/').Equals(target.File, StringComparison.OrdinalIgnoreCase) &&
                    (target.NodeId != null ? here.NodeId == target.NodeId : here.Line >= target.Line))
                {
                    seekText = true;
                }
                // Structural nodes yield before the next visible line. Freeze
                // that line, even when it belongs to a different graph node.
                if (seekText && story.Kind is not ("preview" or "wait"))
                {
                    reached = true;
                    break;
                }
                if (story.Kind is "choice" or "input" || story.Kind == "wait" && !story.Triggers.IsEmpty) break;
                if (story.CanAdvance) ExecuteTurn("advance", 0, null, false);
                else if (story.NeedsTick) ExecuteTurn("tick", 0,
                    Math.Clamp(story.RemainingSeconds ?? 1, .001, 60).ToString("R", CultureInfo.InvariantCulture), false);
                else break;
            }
        }
        FinishSaves(true);
        return Snapshot();
    }

    private void ExecuteTurn(string command, int option, string? text, bool cancel)
    {
        bool panelVisible = story.Kind is "dialogue" or "choice" or "input";
        history.Execute(command, option, text, cancel);
        // Hiding the panel is itself an event. Record it once, outside
        // IStoryExecutor, so replay consumes the recorded action exactly once.
        if (panelVisible && story.Kind == "wait" && story.Triggers.Any(t => t.Kind == "text_closed"))
            history.Execute("trigger", command: Encode(new("text_closed")));
    }

    bool IStoryExecutor.Execute(StoryAction action, StoryExecutionMode mode, PluginInput? liveInput)
    {
        switch (action.Kind)
        {
            case "trigger" when action.Command is { Length: <= 8192 } signal:
                DispatchTrigger(signal);
                break;
            case "system_continue" when story.Kind == "system_save":
            case "advance" when story.CanAdvance:
                Resume(null);
                break;
            case "choose" when story.Kind == "choice" && action.Option >= 1 && action.Option <= story.Options.Length:
                Resume(action.Option);
                break;
            case "tick" when story.NeedsTick && double.TryParse(action.Command, NumberStyles.Float,
                CultureInfo.InvariantCulture, out double seconds) && seconds is > 0 and <= 60:
                Resume(null, seconds);
                break;
            case "input" when story.Input is { } input && action.Command is { Length: <= 8192 } text:
                if (action.Cancel && input.BranchOnResult && input.HasCancelOutput) Resume("cancel");
                else if (action.Cancel) throw new InvalidDataException("Отмена недоступна.");
                else if (input.ValidateAnswer(text))
                {
                    machine!["state." + input.Variable] = text;
                    Resume("success");
                }
                else if (input.BranchOnResult && input.HasErrorOutput) Resume("error");
                else
                {
                    story = story with { InputFeedback = input.FailureMessage };
                    if (Display?.Input is { } visible) Display = Display with { InputFeedback = visible.FailureMessage };
                }
                break;
            case "text_speed" when action.Option is >= 0 and <= CommandDefaults.MaximumDialogueSpeed:
                speed = action.Option;
                break;
            default:
                throw new InvalidDataException($"Unexpected command {action.Kind} in {story.Kind}");
        }
        return false;
    }

    private void Initialize()
    {
        machine?.Dispose();
        speed = initialSpeed ?? -1;
        journalFrame = 0;
        translated.Clear();
        Display = null;
        visuals = SceneSnapshot.Empty;
        machine = LuaMachine.Create();
        var lua = machine;
        lua["kne_seed"] = seed;
        lua["kne_interactive"] = true;
        lua.Register(budget, nameof(LuaExecutionBudget.ShouldStop), "kne_should_stop", true);
        lua.Register(this, nameof(Code), "kne_scene_code_result", true);
        lua.Register(this, nameof(Choice), "kne_prepare_choice", true);
        lua.Register(this, nameof(SetSpeed), "kne_set_dialogue_speed", true);
        lua.Register(this, nameof(GetSpeed), "kne_dialogue_speed", true);
        lua.Register(this, nameof(PrepareInput), "kne_prepare_input", true);
        lua.Register(this, nameof(RecordChoice), "kne_record_history_choice", true);
        lua.Register(this, nameof(ValidateTrigger), "kne_validate_trigger", true);
        lua.Register(this, nameof(TriggerMatches), "kne_trigger_matches", true);
        lua.Register(this, nameof(TriggerOnce), "kne_trigger_once", true);
        lua.InstallBase();
        lua.DoString("state = " + LuaValues.StateLiteral(project.InitialState), "KNE initial state");
        lua.ApplyPolicy(true);
        lua.InstallScheduler();
        BindScene(lua);
        lua.Register(this, nameof(Fragments), "kne_prepare_inline_dialogue", true);
        lua.Register(this, nameof(Inline), "kne_inline_text", true);
        lua.InstallNarrative();
        lua.InstallChoices();
        lua.InstallTextInput();
        lua.DoString("""
            function kne_should_publish_variables() return false end
            function kne_error_snapshot_needed() return false end
            function kne_record_script_context() end
            function kne_record_script_error() end
            function kne_scene_check_call(_, depth) return depth < 64 and "" or "Call depth exceeded" end
            function kne_scene_select() end
            -- Admission rejects scenes that disable triggers.
            function kne_scene_trigger() return true end
            function kne_scene_present() end
            function kne_scene_leave() end
            function kne_scene_restore() end
            function kne_scene_retain() end
            function kne_scene_release() end
            function kne_scene_exit() end
            function kne_transition_pending() end
            function restart_game() return kne_end("restart") end
            function kne_validate_end(action)
                return (action == "menu" or action == "restart" or action == "exit" or action == "menu_reset") and "" or "Unsupported end action"
            end
            function kne_clear_remembered_text() end
            kne_inline_known = {}
            for key in pairs(state) do kne_inline_known[key] = true end
            setmetatable(state, {__newindex = function(values, key, value)
                kne_inline_known[key] = true; rawset(values, key, value)
            end})
            function kne_prepare_dialogue(speaker,character,effect)
                assert(not character)
                return {[0]=speaker,[2]=effect,[3]=""}
            end
            """, "KNE reviewed game services");
        if (project.Full) { lua.InstallLogic(); InitializeSystem(lua); }
        if (debugger != null)
        {
            lua["kne_debug_enabled"] = true;
            lua.Register(this, nameof(ShouldPause), "kne_debug_should_pause", true);
            lua.Register(this, nameof(WaitForDebugger), "kne_debug_wait", true);
            lua.Register(this, nameof(ReceiveVariables), "kne_receive_variables", true);
            lua.DoString("kne_diagnostics_baseline()", "KNE debugger");
        }
        if (project.Draft is { Scene: false }) lua["kne_editor"] = true;
        lua.InstallHook();
        lua.DeclareSceneFunctions(project.Program, default);
        lua.InitializeScripts(project.Program);
        lua.Preload(project.Program, default);
    }

    private JsonElement variables;
    public void ReceiveVariables(NLua.LuaTable snapshot)
    {
        using (snapshot) variables = JsonSerializer.SerializeToElement(LuaValues.ReadDiagnostics(snapshot));
    }

    public bool ShouldPause(string file, int line, string node) =>
        !history.IsReplaying && debugger?.ShouldPause(file, line, node) == true;

    public void WaitForDebugger(string file, int line, string node)
    {
        // Only the VM thread reads Lua state. A disconnect releases Wait.
        if (debugger != null && !history.IsReplaying)
            budget.ExcludeWait(debugger.Wait(new(file, line, node.Length == 0 ? null : node), variables, default));
    }

    public void RecordChoice(int option)
    {
        if (option > 0 && option <= story.Options.Length)
        {
            journal.Record("", InlineText.Parse(story.Options[option - 1]).Text, true);
            if (Display != null) Remember("", Display.Options[option - 1]);
        }
    }

    SystemReplayEntry IStoryExecutor.CallSystem(string operation, JsonElement arguments)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            // The coroutine is synchronous. Exclude time spent awaiting the
            // player (including the human response) from its CPU deadline.
            // The history records the port. Replay consumes that result
            // without re-running plugin code or reopening a game screen.
            if (operation=="kne_execute_plugin_block")
            {
                if (Extensions==null || arguments.GetArrayLength()!=2) throw new InvalidDataException("Блок SDK v2 недоступен.");
                var id=arguments[0].GetString()!;
                var payload=JsonElement.Parse(arguments[1].GetString()!);
                var port=Extensions.ExecuteBlockAsync(id,payload,project.PortCount(id)).GetAwaiter().GetResult();
                return new(operation,arguments,JsonSerializer.SerializeToElement(port),null);
            }
            var result = system(new(operation, arguments)).GetAwaiter().GetResult();
            return new(operation, arguments, result.Value, result.Error);
        }
        finally { budget.ExcludeWait(Stopwatch.GetTimestamp() - started); }
    }

    public string[] PrepareInput(string json)
    {
        var input = JsonSerializer.Deserialize<TextInputSettings>(json, Settings)!;
        input.Validate();
        if (input.StateArray != null) throw new NotSupportedException();
        return [json, ""];
    }

    public string[] Fragments(string text, int flags) =>
        LuaInlineText.Fragments(LuaInlineText.Resolve(machine!, text, visuals.Fonts.ContainsKey), flags);

    public string Inline(string text) => InlineText.ToMarkup(LuaInlineText.Resolve(machine!, text, visuals.Fonts.ContainsKey));

    private void Resume(object? answer, double seconds = 0, string? signal = null)
    {
        // Lua records the chosen option during resume. Retain the previous
        // display until that callback has read the localized option label.
        story = machine!.Resume((e, table) =>
        {
            if (project.Draft != null)
                location = table?["file"] is string file ? new PreviewLocation(file, Convert.ToInt32(table["line"]),
                    table["node"] as string, Convert.ToInt32(table["functionline"])) : null;
            Display = null;
            var next = new StorySnapshot(e.Kind, e.Speaker, e.Text, [.. e.Options])
            {
                PresentationId = Convert.ToInt64(table?["presentation_id"] ?? 0),
                Triggers = ReadTriggers(table)
            };
            var frame = e.Kind switch
            {
                "dialogue" => Dialogue(next, table!),
                "choice" => next with
                {
                    RemainingSeconds = table!["remaining"] is { } time ? Convert.ToDouble(time) : null,
                    ChoiceOptions = table!["choice_states"] is string json
                        ? [.. JsonSerializer.Deserialize<ChoiceOptionState[]>(json)!] : null,
                    ChoiceTextAlignment = Enum.TryParse<ChoiceTextAlignment>(table["choice_text_alignment"] as string, out var a) ? a : null,
                    ChoicePlacement = Enum.TryParse<ChoicePlacement>(table!["choice_placement"] as string, out var p) ? p : null,
                    ChoiceTimer = table["seconds"] is { } value ? new ChoiceTimerState(Convert.ToDouble(value),
                        Convert.ToDouble(table["remaining"] ?? value), (string)table["timer_display"]) : null
                },
                "input" => InputFrame(next, (string)table!["input"]),
                "preview" when project.Draft != null => next,
                "wait" when !next.Triggers.IsEmpty => next,
                "system_save" => next,
                "completed" when e.EndAction is null or "menu" or "restart" or "menu_reset" or "exit" => next with { EndAction = e.EndAction ?? "menu" },
                _ => throw new InvalidDataException($"Unsupported Lua event {e.Kind}")
            };
            if (language != null && language != project.Language && table != null)
                Display = Translate(frame, table);
            return frame;
        }, answer, seconds, tick: seconds > 0, signal: signal);
        // Reveal and final display are two events for the same authored line.
        if (story.Kind == "dialogue" && (story.PresentationId == 0 || story.PresentationId != journalFrame))
        {
            journalFrame = story.PresentationId;
            journal.Record(InlineText.Parse(story.Speaker).Text, InlineText.Parse(story.Text).Text, false);
            if (Display != null) Remember(Display.Speaker, Display.Text);
        }
    }

    private static StorySnapshot InputFrame(StorySnapshot next, string json)
    {
        var settings = JsonSerializer.Deserialize<TextInputSettings>(json, Settings)!;
        // The prompt is both the displayed question and the accessible name.
        return next with { Text = settings.Prompt, Input = settings, IsSkippable = false };
    }

    public string[] Code(string path) => [project.SceneCode(path), ""];
    public int GetSpeed() => speed;
    public string SetSpeed(int value)
    {
        if (value is < 0 or > CommandDefaults.MaximumDialogueSpeed) return "Unsupported text speed";
        speed = value;
        return "";
    }

    public string[] Choice(string json)
    {
        var request = JsonSerializer.Deserialize<ChoiceRequest>(json, Settings)
            ?? throw new InvalidDataException("Empty choice");
        request.Validate();
        if (request.Options.Any(o => o.Lock != null)) throw new NotSupportedException();
        return ["", JsonSerializer.Serialize(request.Options.Select(o => new ChoiceOptionState(o.Text, true))), (request.Timer?.Seconds ?? -1).ToString("R", CultureInfo.InvariantCulture),
            (request.Timer?.DefaultOption ?? 1).ToString(CultureInfo.InvariantCulture), request.Timer?.TimerDisplay ?? "",
            request.Options.Count.ToString(CultureInfo.InvariantCulture), .. request.Options.Select(o => o.Text),
            request.Prompt, request.Placement?.ToString() ?? "", request.TextAlignment?.ToString() ?? ""];
    }

    public void Dispose() => machine?.Dispose();
}
