// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text;
using NLua;
using static KNE.LuaValues;

namespace KNE;

public readonly record struct LuaStoryEvent(string Kind, string Speaker, string Text, IReadOnlyList<string> Options,
    string File, int Line, string? Node, int? FunctionLine, string? EndAction = null, string? EndScreen = null);

public sealed partial class LuaMachine
{
    public void DeclareSceneFunctions(StoryProgram program, CancellationToken executionToken)
    {
        // Keep the original order while crossing the managed/Lua boundary once
        // per batch. Bound the chunks so cancellation remains responsive.
        var chunk = new StringBuilder();
        foreach (var batch in program.Functions.Chunk(128))
        {
            executionToken.ThrowIfCancellationRequested();
            chunk.Clear().AppendLine("local declare = kne_declare_function");
            foreach (var function in batch)
                chunk.Append("declare(").Append(LuaQuote(function.Name)).Append(',').Append(LuaQuote(function.Path)).AppendLine(")");
            DoString(chunk.ToString(), "KNE scene catalog");
        }
    }

    public void InitializeScripts(StoryProgram program, Action<string, Action>? trace = null)
    {
        using var load = (LuaFunction)this["kne_load_script"];
        foreach (var script in program.Initialization)
        {
            if (script.Equals(program.DebugFile, StringComparison.OrdinalIgnoreCase)) continue;
            if (trace == null) load.Call(script);
            else trace(script, () => load.Call(script));
        }
    }

    public void Preload(StoryProgram program, CancellationToken executionToken)
    {
        // Compile only the first scene and its predicted neighbors. The
        // scheduler compiles other files on demand without executing them here.
        using var prepare = (LuaFunction)this["kne_prepare_script"];
        foreach (var path in program.Source.OpeningScenes())
        {
            executionToken.ThrowIfCancellationRequested();
            if (!path.Equals(program.DebugFile, StringComparison.OrdinalIgnoreCase)) prepare.Call(path);
        }
    }

    // Only the interactive and Visual Lua paths yield. The caller resumes them
    // after the scene-start callback has returned, under the same session gate.
    public bool Start(StoryProgram active, bool preMenu, bool interactive, Action<string> sceneStarted)
    {
        string? debugFile = active.DebugFile;
        string path = preMenu ? active.Source.PreMenuPath() : active.EntryPath;
        using (var load = (LuaFunction)this["kne_load_script"])
        {
            if (debugFile == null) load.Call(path);
        }
        if (debugFile != null)
        {
            this["kne_debug_module"] = active.Source.ChunkPath(debugFile);
            DoString("""
                kne_story = kne_scene_thread(function()
                    return kne_run_scene(function() kne_load_script(kne_debug_module) end)
                end)
                """, "KNE Visual Lua debug");
            return true;
        }
        string entryName = active.Source.EntryFunction(path, preMenu);
        var entry = this[entryName];
        using (entry as LuaFunction) this["kne_entry"] = entry;
        sceneStarted(entryName);
        using var main = this["kne_entry"] as LuaFunction ?? throw new InvalidDataException("Не найдена игровая функция: " + entryName);
        if (interactive)
        {
            DoString("kne_story = kne_scene_thread(function() return kne_run_scene(kne_entry) end)", "KNE scene");
            return true;
        }
        using var run = (LuaFunction)this["kne_run_scene"];
        run.Call(main);
        return false;
    }

    // The host may read extension fields synchronously. Never put a LuaTable in
    // session history. It is released here even if a host decoder throws.
    public T Resume<T>(Func<LuaStoryEvent, LuaTable?, T> decode, object? answer = null,
        double seconds = 0, bool tick = false, string? signal = null)
    {
        using var resume = (LuaFunction)this["kne_resume"];
        object[] result = resume.Call(answer, seconds, tick, signal);
        using var value = result.Length > 1 ? result[1] as LuaTable : null;
        if ((string)result[0] == "dead")
            return decode(new("completed", "", "", Array.Empty<string>(), "", 0, null, null,
                value?["action"] as string, value?["screen"] as string), null);

        if (value == null) throw new InvalidDataException("Сцена приостановлена без реплики или выбора.");
        string kind = value["kind"] as string ?? "";
        if (kind is not ("dialogue" or "choice" or "input" or "preview" or "wait" or "text_pause" or "clear_text" or "system_save")) throw new InvalidDataException("Неизвестное событие сцены: " + kind);
        var options = new List<string>();
        if (kind == "choice")
        {
            using var table = (LuaTable)value["options"];
            for (int i = 1; i <= 20 && table[i] is string label; i++) options.Add(label);
        }
        return decode(new(kind, value["speaker"] as string ?? "", value["text"] as string ?? "", options.AsReadOnly(),
            value["file"] as string ?? "", Convert.ToInt32(value["line"] ?? 0), value["node"] as string,
            value["functionline"] == null ? null : Convert.ToInt32(value["functionline"])), value);
    }

    public void InstallHook() => DoString("""
        do
            local stop, fail = kne_should_stop, error
            local function hook(event, line)
                if stop() then fail("KNE_EXECUTION_CANCELLED", 0) end
                if kne_should_publish_variables() then kne_publish_variables(coroutine.running()) end
                if kne_debug_enabled and event == "line" then
                    local info = debug.getinfo(2, "S")
                    if info and info.source:sub(1, 1) == "@" then
                        local file = info.source:sub(2)
                        if kne_debug_should_pause(file, line, "") then
                            kne_publish_variables(coroutine.running())
                            kne_debug_wait(file, line, "")
                        end
                    end
                end
            end
            local mask = kne_debug_enabled and "l" or ""
            debug.sethook(hook, mask, 10000)
            if kne_story and coroutine.status(kne_story) ~= "dead" then
                debug.sethook(kne_story, hook, mask, 10000)
            end
        end
        """, "KNE execution limit");
}
