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
internal sealed class StorySession(GameProject project, Func<SystemCall, Task<SystemReply>> system) : IDisposable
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

    internal RuntimeSnapshot Execute(string command, int option, string? text, double seconds)
    {
        budget.Begin(TimeSpan.FromSeconds(5), CancellationToken.None);
        switch (command)
        {
            case "prepare_opening" when machine == null:
                Initialize();
                break;
            case "start" when machine != null && (story == StorySnapshot.Empty || story.Completed):
                if (story.Completed) Initialize();
                machine.Start(project.Program, false, true, _ => { });
                Resume(null);
                break;
            case "advance" when story.CanAdvance:
                Resume(null);
                break;
            case "choose" when story.Kind == "choice" && option >= 1 && option <= story.Options.Length:
                Resume(option);
                break;
            case "tick" when story.ChoiceTimer is { } timer && seconds == timer.RemainingSeconds:
                Resume(null, seconds);
                break;
            case "input" when story.Input is { } input && text != null && text.Length <= 8192:
                if (!input.ValidateAnswer(text)) throw new InvalidDataException("Invalid answer.");
                machine!["state." + input.Variable] = text;
                Resume("success");
                break;
            default:
                throw new InvalidDataException($"Unexpected command {command} in {story.Kind}");
        }

        // Snapshot only the selected branch. The caller can verify that the
        // answer reached Lua rather than merely dismissing a local button.
        return new(project.Window, story, SceneSnapshot.Empty,
            Variables: JsonSerializer.SerializeToElement(new { route = machine!["state.route"] }));
    }

    private void Initialize()
    {
        machine?.Dispose();
        speed = -1;
        machine = LuaMachine.Create();
        var lua = machine;
        lua["kne_seed"] = Random.Shared.Next();
        lua["kne_interactive"] = true;
        lua.Register(budget, nameof(LuaExecutionBudget.ShouldStop), "kne_should_stop", true);
        lua.Register(this, nameof(Code), "kne_scene_code_result", true);
        lua.Register(this, nameof(Choice), "kne_prepare_choice", true);
        lua.Register(this, nameof(SetSpeed), "kne_set_dialogue_speed", true);
        lua.Register(this, nameof(GetSpeed), "kne_dialogue_speed", true);
        lua.Register(this, nameof(PrepareInput), "kne_prepare_input", true);
        lua.Register(this, nameof(Request), "kne_host_request", true);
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
            function kne_record_history_choice() end
            function kne_validate_end(action)
                return action == "menu" and "" or "Unsupported end action"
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
        var started = Stopwatch.GetTimestamp();
        try
        {
            // The coroutine is synchronous. Exclude time spent awaiting the
            // player (including the human response) from its CPU deadline.
            var result = system(new(operation, JsonSerializer.SerializeToElement(argument))).GetAwaiter().GetResult();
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
                    ChoicePlacement = Enum.TryParse<ChoicePlacement>(table!["choice_placement"] as string, out var p) ? p : null,
                    ChoiceTimer = table["seconds"] is { } value ? new ChoiceTimerState(Convert.ToDouble(value),
                        Convert.ToDouble(value), (string)table["timer_display"]) : null
                },
                "input" => InputFrame(next, (string)table!["input"]),
                "completed" when e.EndAction == "menu" => next with { EndAction = e.EndAction },
                _ => throw new InvalidDataException($"Unsupported Lua event {e.Kind}")
            };
        }, answer, seconds, tick: seconds > 0);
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
        return ["", "[]", (request.Timer?.Seconds ?? -1).ToString("R", CultureInfo.InvariantCulture),
            (request.Timer?.DefaultOption ?? 1).ToString(CultureInfo.InvariantCulture), request.Timer?.TimerDisplay ?? "",
            request.Options.Count.ToString(CultureInfo.InvariantCulture), .. request.Options.Select(o => o.Text),
            request.Prompt, request.Placement?.ToString() ?? "", request.TextAlignment?.ToString() ?? ""];
    }

    public void Dispose() => machine?.Dispose();
}
