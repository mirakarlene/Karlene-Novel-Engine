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
internal sealed class StorySession(GameProject project, Func<SystemCall, Task<SystemReply>> system) : IDisposable, IStoryExecutor
{
    private readonly LuaExecutionBudget budget = new();
    private LuaMachine? machine;
    private StorySnapshot story = StorySnapshot.Empty;
    private long frame;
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

    private RuntimeSnapshot Snapshot() => new(project.Window, story, SceneSnapshot.Empty, journal.Snapshot, State());

    internal SessionCheckpoint Capture()
    {
        if (story.Kind == "idle" || story.Completed) throw new InvalidOperationException("Нет активной сцены.");
        return new(1, project.Root, project.Program.Fingerprint, seed, [.. history.Snapshot()], story, State())
        {
            SystemResults = history.SystemResults() is { } results ? [.. results] : null,
            DialogueJournal = journal.Snapshot, DialoguePosition = journal.Snapshot.Position
        };
    }

    internal RuntimeSnapshot Restore(SessionCheckpoint point)
    {
        if (point.Version != 1 || point.Fingerprint != project.Program.Fingerprint ||
            !string.Equals(project.Root, point.ProjectPath, StringComparison.OrdinalIgnoreCase) ||
            point.State.ValueKind != JsonValueKind.Object || point.History.IsDefault ||
            point.Lists is { } lists && (lists.ValueKind != JsonValueKind.Object || lists.EnumerateObject().Any()))
            throw new InvalidDataException("Слот несовместим с этой версией проекта.");
        SessionStateRules.ValidateValue(point.State);
        seed = point.Seed;
        budget.Begin(TimeSpan.FromSeconds(10), default);
        history = new(this);
        // Replay starts before init. Persistent writes and permission requests
        // consume recorded results and must never reach the live host twice.
        history.Replay(point.History, point.SystemResults, StorySignature.For(point.Frame),
            point.InitialDialogueSpeed, () =>
            {
                machine!.DoString("for k in pairs(state) do state[k]=nil end; local saved=" +
                    LuaValues.StateLiteral(point.State) + "; for k,v in pairs(saved) do state[k]=v end", "KNE restore");
                if (point.DialogueJournal != null) journal.Restore(point.DialogueJournal);
            });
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

    internal RuntimeSnapshot Execute(string command, int option, string? text, double seconds, bool cancel = false)
    {
        budget.Begin(TimeSpan.FromSeconds(5), default);
        if (command == "prepare_opening" && machine == null)
        {
            history = new(this);
            Initialize();
        }
        else if (command == "start" && machine != null && (story.Kind == "idle" || story.Completed))
        {
            if (story.Completed)
            {
                history = new(this);
                seed = Random.Shared.Next();
                journal = new();
                Initialize();
            }
            history.Start();
        }
        else if (machine != null)
            history.Execute(command, option, command == "tick" ? seconds.ToString("R", CultureInfo.InvariantCulture) : text, cancel);
        else throw new InvalidDataException("Session not prepared");
        return Snapshot();
    }

    bool IStoryExecutor.Execute(StoryAction action, StoryExecutionMode mode, PluginInput? liveInput)
    {
        switch (action.Kind)
        {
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
                else story = story with { InputFeedback = input.FailureMessage };
                break;
            case "text_speed" when action.Option is >= 0 and <= 100:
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
        speed = -1;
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
        lua.Register(this, nameof(Request), "kne_host_request", true);
        lua.Register(this, nameof(RecordChoice), "kne_record_history_choice", true);
        lua.InstallBase();
        lua.InstallScheduler();
        lua.InstallNarrative();
        lua.InstallChoices();
        lua.InstallTextInput();
        // These two reviewed projects need no plugin, journal or scene
        // overrides. The host checks both the operation and its arguments.
        lua.DoString("""
            function kne_should_publish_variables() return false end
            function kne_error_snapshot_needed() return false end
            function kne_record_script_context() end
            function kne_record_script_error() end
            function kne_scene_enter() return "" end
            function kne_scene_check_call(_, depth) return depth < 64 and "" or "Call depth exceeded" end
            function kne_scene_select() end
            function kne_scene_present() end
            function kne_scene_leave() end
            function kne_scene_restore() end
            function kne_scene_retain() end
            function kne_scene_release() end
            function kne_scene_exit() end
            -- End nodes clear the shader stack. Neither reviewed project can install one.
            function clear_shaders(suppress) assert(not suppress) end
            function kne_transition_pending() end
            function restart_game() return kne_end("restart") end
            function kne_validate_end(action)
                return (action == "menu" or action == "restart") and "" or "Unsupported end action"
            end
            function kne_inline_text(text) return text end
            function kne_prepare_dialogue(speaker,character,effect)
                assert(not character)
                return {[0]=speaker,[2]=effect,[3]=""}
            end
            function kne_prepare_inline_dialogue(text)
                local n = utf8.len(text)
                return {[0]="",1,text,"final",n,n}
            end
            local function request(operation, argument)
                local result = kne_host_request(operation, argument)
                if result[1] ~= "" then error(result[1], 2) end
                return result[0]
            end
            persistent = setmetatable({}, {__newindex = function(_, k, v)
                assert(k == "last")
                request("persistent_set", v)
            end})
            function clipboard_read() return request("clipboard_read", "") end
            function play_sound(path) request("play_sound", path) end
            """, "KNE reviewed game services");
        lua.InstallHook();
        lua.DeclareSceneFunctions(project.Program, default);
        lua.InitializeScripts(project.Program);
        lua.Preload(project.Program, default);
    }

    public string[] Request(string operation, string argument)
    {
        if (!project.Full) throw new InvalidOperationException("No services in A-min");
        if (operation == "play_sound")
        {
            if (!history.IsReplaying) return Invoke(operation, JsonSerializer.SerializeToElement(argument));
            return ["", ""];
        }
        var result = history.CallSystem(operation, operation switch
        {
            "persistent_set" => JsonSerializer.SerializeToElement(new[] { "last", argument }),
            "clipboard_read" => JsonSerializer.SerializeToElement(Array.Empty<string>()),
            _ => throw new InvalidDataException(operation)
        });
        return [result.Value.ValueKind == JsonValueKind.String ? result.Value.GetString()! : "", result.Error ?? ""];
    }

    public void RecordChoice(int option)
    {
        if (option > 0 && option <= story.Options.Length)
            journal.Record("", InlineText.Parse(story.Options[option - 1]).Text, true);
    }

    SystemReplayEntry IStoryExecutor.CallSystem(string operation, JsonElement arguments)
    {
        string[] reply = Invoke(operation, operation == "persistent_set" ? arguments[1] : JsonSerializer.SerializeToElement(""));
        return new(operation, arguments, operation == "clipboard_read" && reply[1] == ""
            ? JsonSerializer.SerializeToElement(reply[0]) : JsonSerializer.SerializeToElement<object?>(null),
            reply[1] == "" ? null : reply[1]);
    }

    private string[] Invoke(string operation, JsonElement argument)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            // The coroutine is synchronous. Exclude time spent awaiting the
            // player (including the human response) from its CPU deadline.
            var result = system(new(operation, argument)).GetAwaiter().GetResult();
            return [result.Value.ValueKind == JsonValueKind.String ? result.Value.GetString()! : "", result.Error ?? ""];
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

    private void Resume(object? answer, double seconds = 0)
    {
        story = machine!.Resume((e, table) =>
        {
            var next = new StorySnapshot(e.Kind, e.Speaker, e.Text, [.. e.Options]) { PresentationId = ++frame };
            return e.Kind switch
            {
                "dialogue" => next with { TextEffect = table!["effect"] is string fx
                    ? JsonSerializer.Deserialize<TextEffectData>(fx, Settings) : null },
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
                "completed" when e.EndAction is "menu" or "restart" => next with { EndAction = e.EndAction },
                _ => throw new InvalidDataException($"Unsupported Lua event {e.Kind}")
            };
        }, answer, seconds, tick: seconds > 0);
        if (story.Kind == "dialogue")
            journal.Record(InlineText.Parse(story.Speaker).Text, InlineText.Parse(story.Text).Text, false);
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
        if (value != 0) return "Unsupported text speed";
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
