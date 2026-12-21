// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

public sealed partial class LuaMachine
{
    public void InstallBase()
    {
        DoString("""
            function print(...)
                local values = {}
                for i = 1, select('#', ...) do values[i] = tostring(select(i, ...)) end
                print_to_ui(table.concat(values, "\t"))
            end
            state = {}
            math.randomseed(kne_seed)
            function init() error("init(приоритет) должен быть первым оператором файла до запуска игры.") end
            for _, name in ipairs({"set_window_title", "set_window_size", "set_bg_color", "background",
                                  "show_character", "hide_character", "play_music", "stop_music", "play_sound",
                                  "show_title", "hide_background", "move_visual", "animate_visual", "screen_shake",
                                  "screen_flash", "camera", "show_screen", "set_audio_channel", "play_audio", "stop_audio", "set_master_volume",
                                  "clear_backgrounds", "clear_sprites", "configure_ui", "show_fps", "show_input", "watermark", "connect_font"}) do
                _G[name] = function(...)
                    local problem = kne_script_api(name, table.pack(...))
                    if problem ~= "" then error(problem, 2) end
                    kne_editor_pause()
                end
            end
            function d(speaker, text)
                if kne_interactive and coroutine.isyieldable() then
                    return coroutine.yield(kne_event_location({kind = "dialogue", speaker = speaker == nil and "" or tostring(speaker), text = tostring(text)}))
                end
                if speaker == nil or tostring(speaker) == "" then
                    print_to_ui(tostring(text))
                else
                    print_to_ui(tostring(speaker) .. ": " .. tostring(text))
                end
            end
            function choice(prompt, options)
                if not kne_interactive or not coroutine.isyieldable() then error("choice() доступен только внутри игровой сцены") end
                if type(options) ~= "table" or #options < 1 or #options > 20 then error("choice() требует от 1 до 20 вариантов") end
                local labels = {}
                for i = 1, #options do
                    if type(options[i]) ~= "string" then error("Варианты choice() должны быть строками") end
                    labels[i] = kne_inline_text(options[i])
                end
                return coroutine.yield(kne_event_location({kind = "choice", text = kne_inline_text(prompt), options = labels,
                    source_text = tostring(prompt), source_options = options}))
            end
            function kne_resume(answer, seconds, tick, signal)
                local ok, event = coroutine.resume(kne_story, answer, seconds, tick, signal)
                if not ok then error(tostring(event), 0) end
                return coroutine.status(kne_story), event
            end
            """, "KNE API");
        DoString(RuntimeDiagnosticsLua.Source, "KNE diagnostics");
    }

    public void InstallScheduler()
    {
        DoString(SceneRuntimeLua.Source, "KNE scene scheduler");
        DoString(CalculationRuntimeLua.Source, "KNE calculations");
    }

    public void InstallShaders()
    {
        DoString("""
            function apply_shader(path, enabled)
                local target, screen = "", ""
                if enabled ~= false then
                    local result = kne_shader_source(path)
                    if result[1] ~= "" then error(result[1], 2) end
                    local setup, problem = load(result[0], "@" .. path .. " · plugins", "t", _G)
                    if not setup then error(problem, 2) end
                    setup()
                    target, screen = result[2], result[3]
                end
                local problem = kne_script_api("apply_shader", table.pack(path, enabled ~= false, target, screen, kne_shader_flow()))
                if problem ~= "" then error(problem, 2) end
                kne_editor_pause()
            end
            function clear_layer_shaders(target, screen, suppress)
                if screen == nil then screen = "" end
                if suppress ~= nil and type(suppress) ~= "boolean" then error("Ожидается true/false для скрытия шейдеров", 2) end
                local problem = kne_script_api("clear_layer_shaders", table.pack(target, screen, suppress == true, kne_shader_flow()))
                if problem ~= "" then error(problem, 2) end
                kne_editor_pause()
            end
            function clear_shaders(suppress)
                if suppress ~= nil and type(suppress) ~= "boolean" then error("Ожидается true/false для скрытия шейдеров", 2) end
                local problem = kne_script_api("clear_shaders", table.pack(suppress == true, kne_shader_flow()))
                if problem ~= "" then error(problem, 2) end
                kne_editor_pause()
            end
            """, "KNE shader activation");
    }

    public void InstallLogic()
    {
        DoString(LogicRuntimeLua.Source, "KNE lists and text");
    }

    public void InstallNarrative()
    {
        DoString(NarrativeRuntimeLua.Source, "KNE narrative");
    }

    public void InstallTextInput()
    {
        DoString("""
            local next_key, value_type = next, type
            function kne_store_input_in_state_array(name, variable, answer)
                local destination = state[name]
                if destination == nil then
                    state[name] = { [variable] = answer }
                    return true
                end
                if value_type(destination) ~= "table" then return false end
                -- A numeric array cannot accept a named key without breaking checkpoint serialization.
                for key in next_key, destination do
                    if value_type(key) ~= "string" then return false end
                end
                destination[variable] = answer
                return true
            end

            function text_input(json)
                if not kne_interactive or not kne_scene_owned(coroutine.running()) then error("text_input() доступен только внутри интерактивной игровой сцены", 2) end
                if type(json) ~= "string" then error("text_input() требует JSON-конфигурацию", 2) end
                local result = kne_prepare_input(json)
                if result[1] ~= "" then error(result[1], 2) end
                return coroutine.yield(kne_event_location({kind = "input", input = result[0], source_input = json}))
            end
            """, "KNE text input");
    }

    public void InstallChoices()
    {
        DoString("""
            function kne_choice(json)
                if not kne_interactive or not kne_scene_owned(coroutine.running()) then error("kne_choice() доступен только внутри интерактивной игровой сцены", 2) end
                local result = kne_prepare_choice(json)
                if result[0] ~= "" then error(result[0], 2) end
                local labels = {}
                for index = 1, tonumber(result[5]) do labels[index] = result[index + 5] end
                local duration = tonumber(result[2])
                return coroutine.yield(kne_event_location({kind = "choice", text = result[6 + #labels], options = labels,
                    choice_states = result[1], seconds = duration >= 0 and duration or nil, source_choice = json,
                    default_option = tonumber(result[3]), timer_display = result[4], choice_placement = result[7 + #labels],
                    choice_text_alignment = result[8 + #labels]}))
            end
            """, "KNE choices");
    }

    public void InstallPlugins()
    {
        DoString("""
            do
                if not kne_plugins_enabled then
                    local function disabled() error("Внешние Lua-модули отключены в режиме без плагинов", 2) end
                    require, dofile, loadfile = disabled, disabled, disabled
                    package.loadlib = disabled
                    package.cpath = ""
                end
                local loaded, loading = {}, {}
                local function execute(path, kind, once)
                    if not kne_plugins_enabled then
                        print_to_ui("Плагин отключён в безопасном режиме: " .. tostring(path))
                        return
                    end
                    for level = 2, 32 do
                        local info = debug.getinfo(level, "Sl")
                        if not info then break end
                        if info.source:sub(1, 1) == "@" then kne_error_context(nil, info); break end
                    end
                    local result = kne_plugin_source(path, kind)
                    if result[2] ~= "" then kne_mark_plugin_failure(); error(result[2], 0) end
                    local source, canonical = result[0], result[1]
                    local key = canonical:lower()
                    if result[3] == "loaded" then loaded[key] = true; return end
                    if once and loaded[key] then return end
                    if loading[key] then kne_mark_plugin_failure(); error("Циклическое подключение плагина: " .. canonical, 0) end
                    loading[key] = true
                    local function run()
                        if canonical:lower():sub(-3) == ".cs" then
                            local problem = kne_plugin_csharp(canonical, source)
                            if problem ~= "" then error(problem, 0) end
                        else
                            local chunk, problem = load(source, "@" .. canonical, "t", _G)
                            if not chunk then
                                kne_record_script_error(canonical, tonumber(problem:match(":(%d+):")) or 0, problem, problem)
                                error(problem, 0)
                            end
                            chunk()
                        end
                    end
                    local ok, problem = xpcall(run, function(problem) return kne_capture_error(nil, problem) end)
                    loading[key] = nil
                    if not ok then kne_mark_plugin_failure(); error(problem, 0) end
                    if once then loaded[key] = true end
                end
                function include_lua(path) execute(path, "lua", true); kne_editor_pause() end
                function include_cs(path) execute(path, "cs", true); kne_editor_pause() end
                function run_script(path) execute(path, "script", false); kne_editor_pause() end
                function call_vlua(path) execute(path, "vlua", false); kne_editor_pause() end
            end
            """, "KNE plugins");
    }

    public void InstallPluginApi()
    {
        DoString("""
            function kne_execute_plugin_block(id, parameters)
                for level = 2, 32 do
                    local info = debug.getinfo(level, "Sl")
                    if not info then break end
                    if info.source:sub(1, 1) == "@" then kne_error_context(nil, info); break end
                end
                local result = kne_plugin_block_bridge(id, parameters)
                if result[1] ~= "" then error(result[1], 2) end
                return tonumber(result[0])
            end
            function kne_plugin_node(kind, id)
                if not kne_sdk_node_hooks then return end
                local info = debug.getinfo(2, "Sl")
                if info and info.source:sub(1, 1) == "@" then kne_error_context(nil, info) end
                local problem = kne_plugin_node_bridge(kind, id)
                if problem ~= "" then error(problem, 2) end
            end
            """, "KNE Plugin API");
    }
}
