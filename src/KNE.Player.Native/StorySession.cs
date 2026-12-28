// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json;

namespace KNE.Player.Native;

// Only the worker creates Lua objects. A-min has a single scene without
// plugins, persistent state, overrides, timers or inherited scene settings.
internal sealed class StorySession(GameProject project) : IDisposable
{
    private readonly LuaExecutionBudget budget = new();
    private LuaMachine? machine;
    private StorySnapshot story = StorySnapshot.Empty;
    private long frame;
    private int speed;

    internal RuntimeSnapshot Execute(string command, int option)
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
        lua.InstallBase();
        lua.InstallScheduler();
        lua.InstallNarrative();
        lua.InstallChoices();
        // Keep the production scheduler, dialogue and coroutine protocol.
        // The audited scene uses plain narration, one speed and no journal.
        // Fail closed on richer content until its host services are ported.
        lua.DoString("""
            function kne_should_publish_variables() return false end
            function kne_error_snapshot_needed() return false end
            function kne_record_script_context() end
            function kne_record_script_error(file,line,trace,problem) error(problem,0) end
            function kne_scene_enter() return "" end
            function kne_scene_select() end
            function kne_scene_present() end
            function kne_scene_exit() end
            function kne_transition_pending() end
            function kne_record_history_choice() end
            function kne_validate_end(action)
                return action == "menu" and "" or "Unsupported end action"
            end
            function kne_inline_text(text) return text end
            function kne_prepare_dialogue(speaker,character,effect)
                assert(not character and not effect)
                return {[0]=speaker,[3]=""}
            end
            function kne_prepare_inline_dialogue(text)
                local n = utf8.len(text)
                return {[0]="",1,text,"final",n,n}
            end
            """, "KNE A-min services");
        lua.InstallHook();
        lua.DeclareSceneFunctions(project.Program, default);
        lua.InitializeScripts(project.Program);
        lua.Preload(project.Program, default);
    }

    private void Resume(int? answer)
    {
        story = machine!.Resume((e, _) => e.Kind switch
        {
            "dialogue" or "choice" => new StorySnapshot(e.Kind, e.Speaker, e.Text, [.. e.Options]) { PresentationId = ++frame },
            "completed" when e.EndAction == "menu" => new StorySnapshot(e.Kind, "", "", []) { EndAction = e.EndAction },
            _ => throw new InvalidDataException($"Unsupported Lua event {e.Kind}")
        }, answer);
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
        var request = JsonSerializer.Deserialize<ChoiceRequest>(json, JsonSerializerOptions.Web)
            ?? throw new InvalidDataException("Empty choice");
        request.Validate();
        if (request.Timer != null || request.Options.Any(o => o.Lock != null)) throw new NotSupportedException();
        return ["", "[]", "-1", "1", "", request.Options.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            .. request.Options.Select(o => o.Text), request.Prompt, "", ""];
    }

    public void Dispose() => machine?.Dispose();
}
