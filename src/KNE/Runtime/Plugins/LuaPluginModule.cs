// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text;
using System.Text.Json;
using NLua;

namespace KNE;

/// <summary>The JSON registration surface shared by Lua manifests and ordinary include_lua modules.</summary>
internal sealed class LuaPluginModule(PluginApi api, Lua lua, LuaPluginSandbox? sandbox = null)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    internal void Install()
    {
        void Bind(string method, string name)
        {
            if (sandbox != null || ProjectSecuritySettings.Load(api.ProjectDirectory).Restricted) LuaExecutionPolicy.Register(lua, this, GetType().GetMethod(method)!, name);
            else { using var callback = lua.RegisterFunction(name, this, GetType().GetMethod(method)!); }
        }
        Bind(nameof(Register), "kne_sdk_register"); Bind(nameof(Event), "kne_sdk_event"); Bind(nameof(TextHook), "kne_sdk_text_hook");
        Bind(nameof(Http), "kne_sdk_http"); Bind(nameof(Download), "kne_sdk_download"); Bind(nameof(Speak), "kne_sdk_speak");
        if (sandbox != null)
        {
            Bind(nameof(ReadText), "kne_sdk_read_text");
            Bind(nameof(WriteText), "kne_sdk_write_text");
        }
        lua["kne_sdk_is_editor"] = api.IsEditor; lua["kne_sdk_is_player"] = api.IsPlayer;
        lua.DoString("""
            kne = kne or {}
            kne.is_editor, kne.is_player = kne_sdk_is_editor, kne_sdk_is_player
            local function check(problem) if problem ~= "" then error(problem, 3) end end
            function kne.register_group(json) check(kne_sdk_register("group", json, "")) end
            function kne.register_block(json, callback) check(kne_sdk_register("block", json, callback)) end
            function kne.register_palette(json) check(kne_sdk_register("palette", json, "")) end
            function kne.on(event, callback) check(kne_sdk_event(event, callback)) end
            function kne.before_text(callback) check(kne_sdk_text_hook(callback)) end
            function kne.http_get(url)
                local result = kne_sdk_http(url); check(result[1]); return result[0]
            end
            function kne.download(url, extension)
                local result = kne_sdk_download(url, extension); check(result[1]); return result[0]
            end
            function kne.speak(text) check(kne_sdk_speak(text)) end
            if kne_sdk_read_text then
                function kne.read_text(path)
                    local result = kne_sdk_read_text(path); check(result[1]); return result[0]
                end
                function kne.write_text(path, text) check(kne_sdk_write_text(path, text)) end
            end
            """, "KNE Lua Plugin API");
    }
    public string Register(string kind, string json, string callback) => Protect(() =>
    {
        if (json.Length > 65536) throw new ArgumentException("Описание расширения больше 64 КБ.");
        switch (kind)
        {
            case "group":
                sandbox?.Demand(PluginPermission.Blocks);
                api.RegisterGroup(JsonSerializer.Deserialize<BlockGroup>(json, Json)!);
                break;
            case "block":
                sandbox?.Demand(PluginPermission.Blocks);
                var block = JsonSerializer.Deserialize<PluginBlock>(json, Json)!;
                if (sandbox == null) api.RegisterLuaBlock(block, callback);
                else
                {
                    sandbox.Demand(PluginPermission.ExecuteCode);
                    if (!LuaSource.IsIdentifier(callback)) throw new ArgumentException("Укажите имя Lua-функции обратного вызова.");
                    api.RegisterBlock(block, (_, values) =>
                    {
                        var result = sandbox.Call(callback, values.ToJsonString());
                        return result.Length == 1 && result[0] is long number
                            ? checked((int)number) : throw new InvalidOperationException("Lua-блок должен вернуть целый номер выхода.");
                    });
                }
                break;
            case "palette":
                sandbox?.Demand(PluginPermission.UserInterface);
                api.RegisterPalette(JsonSerializer.Deserialize<PluginPalette>(json, Json)!);
                break;
            default: throw new ArgumentException("Неизвестная регистрация: " + kind);
        }
    });
    public string Event(string name, string callback) => Protect(() =>
    {
        sandbox?.Demand(PluginPermission.ExecuteCode);
        CheckFunction(callback);
        api.On(name, value => Invoke(callback, value.Data.GetRawText()));
    });
    public string TextHook(string callback) => Protect(() =>
    {
        sandbox?.Demand(PluginPermission.ExecuteCode);
        CheckFunction(callback);
        api.BeforeExecute("Dialogue", value =>
        {
            var result = Invoke(callback, value.Text, value.Speaker);
            if (result.Length > 0 && result[0] != null) value.Text = result[0] as string ?? throw new ArgumentException("Hook текста должен вернуть строку.");
            if (result.Length > 1 && result[1] != null) value.Speaker = result[1] as string ?? throw new ArgumentException("Hook имени должен вернуть строку.");
        });
    });
    public string[] Http(string url) => Result(() =>
    {
        sandbox?.Demand(PluginPermission.Network);
        using var request = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, url);
        return Encoding.UTF8.GetString(api.Assets.SendAsync(request).GetAwaiter().GetResult());
    });
    public string[] Download(string url, string extension) => Result(() =>
    {
        sandbox?.Demand(PluginPermission.Network);
        sandbox?.Demand(PluginPermission.FileSystem);
        return api.Assets.DownloadAsync(new Uri(url), extension).GetAwaiter().GetResult();
    });
    public string Speak(string text) => Protect(() =>
    {
        sandbox?.Demand(PluginPermission.ExecuteCode);
        api.Media.Speak(text);
    });
    public string[] ReadText(string path) => Result(() => sandbox!.ReadText(api.ProjectDirectory, path));
    public string WriteText(string path, string text) => Protect(() => sandbox!.WriteText(path, text));
    private object[] Invoke(string callback, params object[] args)
    {
        if (sandbox != null) return sandbox.Call(callback, args);
        using var function = lua.GetFunction(callback);
        return function.Call(args);
    }
    private void CheckFunction(string callback)
    {
        if (!LuaSource.IsIdentifier(callback)) throw new ArgumentException("Укажите имя Lua-функции обратного вызова.");
        using var function = lua.GetFunction(callback) ?? throw new ArgumentException("Не найдена Lua-функция: " + callback);
    }
    private static string Protect(Action action) { try { action(); return ""; } catch (Exception error) when (error is not OperationCanceledException) { return "Plugin API: " + error.Message; } }
    private static string[] Result(Func<string> action) { try { return [action(), ""]; } catch (Exception error) when (error is not OperationCanceledException) { return ["", "Plugin API: " + error.Message]; } }
}
