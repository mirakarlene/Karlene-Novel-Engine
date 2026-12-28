// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json;
using NLua;
using static KNE.LuaValues;

namespace KNE.Player.Native;

internal sealed partial class StorySession
{
    private void InitializeSystem(LuaMachine lua)
    {
        lua.Register(this, nameof(InvokeSystemForLua), "kne_system_call", true);
        string globalFunctions = string.Join(",", GameProject.Services
            .Where(name => name is not ("save_named" or "restart_game" or "exit_game" or "return_to_menu" or
                "show_input" or "show_fps" or "watermark" or "connect_font" or "global_timer"))
            .Select(LuaQuote));
        lua.DoString("local functions = {" + globalFunctions + "}\n" + """
            local host, compile = kne_system_call, load
            local function request(operation, ...)
                local result = host(operation, table.pack(...))
                if result[1] ~= '' then error(result[1], 3) end
                return assert(compile('return ' .. result[0], 'KNE system result', 't', {}))()
            end
            for _, operation in ipairs(functions) do
                _G[operation] = function(...) return request(operation, ...) end
            end
            persistent = setmetatable({}, {
                __index = function(_, key) return persistent_get(key) end,
                __newindex = function(_, key, value)
                    if value == nil then persistent_delete(key) else persistent_set(key, value) end
                end,
                __metatable = false
            })
            function restart_game() kne_end('restart') end
            function exit_game() kne_end('exit') end
            function return_to_menu() kne_end('menu_reset') end
            function global_timer(action, format)
                local now = action == 'show' or action == 'reset'
                kne_script_api('global_timer', {action, format, now and request('play_time') * 60 or 0})
            end
            function save_named(slot)
                if type(slot) ~= 'string' then error('Нужно имя слота сохранения', 2) end
                if not kne_interactive or not kne_scene_owned(coroutine.running()) then
                    error('Сохранение доступно только внутри игровой сцены', 2)
                end
                coroutine.yield(kne_event_location({kind = 'system_save', text = slot}))
            end
            """, "KNE system API");
    }

    /// <summary>Returns a typed Lua literal and an error separately across the Lua coroutine boundary.</summary>
    public string[] InvokeSystemForLua(string operation, LuaTable arguments)
    {
        using (arguments)
        {
            try
            {
                if (!project.Full || !GameProject.Services.Contains(operation) || operation == "save_named")
                    throw new InvalidOperationException("Неизвестная системная команда.");
                int count = Convert.ToInt32(arguments["n"]);
                if (count < 0 || count > (operation == "show_video" ? 6 : 3))
                    throw new ArgumentException("Слишком много аргументов системной команды.");
                var values = new object?[count];
                for (int i = 0; i < count; i++)
                {
                    if (arguments[i + 1] is LuaTable table)
                    {
                        using (table) values[i] = ReadState(table, 0, allowArray: true);
                    }
                    else values[i] = arguments[i + 1] switch
                    {
                        null => null,
                        string or bool or long or int or double => arguments[i + 1],
                        _ => throw new ArgumentException("Неподдерживаемый тип аргумента.")
                    };
                }
                var args = JsonSerializer.SerializeToElement(values);
                var entry = history.CallSystem(operation, args);
                return entry.Error == null ? [StateLiteral(entry.Value), ""] : ["", entry.Error];
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                return ["", "Мета и система: " + error.Message];
            }
        }
    }

    // A named save yields before returning to Lua. Restoring that exact
    // yield must resume the coroutine without overwriting the user's slot.
    private void FinishSaves(bool write)
    {
        while (story.Kind == "system_save")
        {
            if (history.Count >= StoryHistory.MaximumActions) throw new InvalidDataException("Слишком длинная история.");
            if (write)
            {
                var arguments = JsonSerializer.SerializeToElement(new object[] { story.Text, Capture() });
                var result = ((IStoryExecutor)this).CallSystem("save_checkpoint", arguments);
                if (result.Error != null) throw new InvalidDataException(result.Error);
            }
            history.Execute("system_continue");
            write = true;
        }
    }
}
