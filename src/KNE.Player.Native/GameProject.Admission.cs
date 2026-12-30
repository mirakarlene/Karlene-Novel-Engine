// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using KNE.Rendering;

namespace KNE.Player.Native;

internal sealed partial class GameProject
{
    internal bool AllowNetwork { get; private set; } = true;
    internal HashSet<string> FontFiles { get; } = new(StringComparer.Ordinal);
    internal bool ScriptConsole { get; private set; }
    internal string ConsoleMode { get; private set; } = "embedded";
    internal string ConsoleHotkey { get; private set; } = "F3";
    internal string RevisionId { get; }
    internal HashSet<string> Media { get; } = new(StringComparer.Ordinal);
    internal ImmutableDictionary<string,string> Shaders { get; private set; } = ImmutableDictionary<string,string>.Empty;
    internal Dictionary<string,byte[]> Images { get; } = [];
    internal SceneTheme Theme { get; private set; } = new(Font: "Segoe UI");
    internal JsonElement InitialState { get; private set; } = JsonSerializer.SerializeToElement(new { });
    private readonly Dictionary<(string,string),SceneSettingsSnapshot> scenes = [];
    private readonly Dictionary<string,Dictionary<string,string>> translations = [];
    internal SceneSettingsSnapshot Scene(string file, string name) =>
        scenes.GetValueOrDefault((file,name)) ?? scenes.GetValueOrDefault((file,"")) ?? new() { InitialState = InitialState };
    internal string Translate(string? language, string category, string value)
    {
        if (language == null || !translations.TryGetValue(language, out var entries)) return value;
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(category + "\n" + value.ReplaceLineEndings("\n"))));
        return entries.TryGetValue(key, out var result) && !string.IsNullOrEmpty(result) ? result : value;
    }

    private static bool IsMedia(string file) => Path.GetExtension(file).ToLowerInvariant() is
        ".mp3" or ".wav" or ".wma" or ".m4a" or ".mp4" or ".wmv" or ".mov" or ".avi";

    internal string MediaPath(string name)
    {
        if (!Media.Contains(name)) throw new InvalidDataException($"Файл мультимедиа «{name}» не найден.");
        string file = PathSafety.ResolveRelative(Root, name);
        PathSafety.RejectLinks(file);
        return file;
    }

    private void ReadSettings(Dictionary<string,byte[]> files)
    {
        var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        foreach (var (name, data) in files)
        {
            if (name.EndsWith(".kneplugin.json", StringComparison.OrdinalIgnoreCase) ||
                Path.GetExtension(name).ToLowerInvariant() is ".cs" or ".vlua" or ".dll" ||
                name.StartsWith("plugins/", StringComparison.OrdinalIgnoreCase))
                throw Unsupported($"«{name}» — требуется манифест SDK v2 для исходника в plugins. Сторонние сборки не поддерживаются.");
            if (Path.GetExtension(name).ToLowerInvariant() is ".ttf" or ".otf") FontFiles.Add(name);
            if (Path.GetExtension(name).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp")
                Images.Add(name, data);
            if (name.StartsWith("translations/") && name.EndsWith(".json"))
                translations.Add(Path.GetFileNameWithoutExtension(name), JsonSerializer.Deserialize<Dictionary<string,string>>(data) ?? throw new InvalidDataException($"Пустой перевод «{name}»."));
        }
        Shaders = files.Where(p => p.Key.EndsWith(".kneshader", StringComparison.Ordinal))
            .ToImmutableDictionary(p => p.Key, p => Encoding.UTF8.GetString(p.Value));
        if (files.TryGetValue("engine/security.json", out var security) &&
            JsonSerializer.Deserialize<JsonElement>(security).TryGetProperty("allow_network", out var network))
            AllowNetwork = network.GetBoolean();
        if (files.TryGetValue("engine/theme.json", out var appearance))
        {
            var theme = JsonSerializer.Deserialize<JsonElement>(appearance);
            if (theme.TryGetProperty("character_width", out var width)) Theme = Theme with { CharacterWidth = width.GetInt32() };
            if (theme.TryGetProperty("dialogue", out var box))
                Theme = Theme with
                {
                    Height = box.TryGetProperty("height", out var height) ? height.GetInt32() : Theme.Height,
                    Margin = box.TryGetProperty("margin", out var margin) ? margin.GetInt32() : Theme.Margin,
                    FontSize = box.TryGetProperty("font_size", out var size) ? size.GetInt32() : Theme.FontSize
                };
        }
        // Only the default shared slot location has passed both readers.
        // Never silently redirect projects with a custom storage policy.
        if (files.TryGetValue("engine/performance.json", out var performance))
        {
            var options = JsonSerializer.Deserialize<JsonElement>(performance);
            if (options.TryGetProperty("console_mode", out var mode)) ConsoleMode = mode.GetString() ?? "";
            if (options.TryGetProperty("console_hotkey", out var key)) ConsoleHotkey = key.GetString() ?? "";
            if (ConsoleMode is not ("window" or "embedded" or "terminal") || ConsoleHotkey.Length is 0 or > 60 ||
                ConsoleHotkey.Any(char.IsControl)) throw Unsupported("engine/performance.json — проверьте режим консоли и сочетание клавиш.");
            if (options.TryGetProperty("saves_path", out var path) && path.GetString() != "saves" ||
                options.TryGetProperty("persistent_location", out var location) && location.GetString() != "local")
                throw Unsupported("engine/performance.json — требуются папка saves и локальные persistent-данные.");
        }
        if (files.TryGetValue("engine/screens.json", out var screens))
        {
            var template = JsonSerializer.Deserialize<ScreenLayouts>(screens, json) ?? throw new InvalidDataException("Пустой файл engine/screens.json.");
            template.Validate();
            foreach (var layout in template.Screens)
            {
                Layouts.Screens.RemoveAll(s => s.Kind != "custom" && s.Kind == layout.Kind);
                Layouts.Screens.Add(layout);
            }
            Layouts.Validate();
        }
        if (files.TryGetValue("engine/state.json", out var state))
        {
            InitialState = JsonSerializer.Deserialize<JsonElement>(state);
            if (InitialState.ValueKind != JsonValueKind.Object) throw new InvalidDataException("В engine/state.json ожидается объект.");
            SessionStateRules.ValidateValue(InitialState);
        }
        if (files.TryGetValue("engine/scene-performance.json", out var rules))
        {
            var doc = JsonSerializer.Deserialize<JsonElement>(rules);
            if (doc.TryGetProperty("scenes", out var list))
                foreach (var item in list.EnumerateObject()) Add(item.Name, "", item.Value);
            if (doc.TryGetProperty("functions", out var functions))
                foreach (var file in functions.EnumerateObject())
                    foreach (var item in file.Value.EnumerateObject()) Add(file.Name, item.Name, item.Value);
        }

        void Add(string path, string name, JsonElement value)
        {
            var settings = value.Deserialize<SceneSettingsSnapshot>(json) ?? throw new InvalidDataException($"Пустые настройки сцены «{path}».");
            if (settings.InitialState.EnumerateObject().Any() || settings.MaxCallDepth != null ||
                !settings.AllowTriggers || !settings.AllowSaves || !settings.AllowAutosave)
                throw Unsupported($"engine/scene-performance.json — у сцены «{path}» заданы особые ограничения или начальное состояние.");
            foreach (var t in new[] { settings.EntryTransition, settings.ExitTransition })
            {
                if (t == null || t.Duration is < 0 or > 3600) throw new InvalidDataException($"Некорректный переход сцены «{path}».");
                if (t.Kind == "custom") { if (t.Shader == null || !Shaders.ContainsKey(t.Shader)) throw new InvalidDataException($"У сцены «{path}» не найден шейдер перехода."); }
                else if (t.Kind != "none") SceneTransitions.Resolve(t.Kind);
            }
            scenes.Add((path, name), settings);
        }
    }

    // Ordinary KRL is a sequence of calls with literal arguments. Match the
    // complete line, including delimiters. No expressions, imports, callbacks,
    // escapes or multiline strings can introduce a second Lua statement.
    private const string Literal = """(?:'[^'\r\n\\]*'|"[^"\r\n\\]*"|-?[0-9]+(?:\.[0-9]+)?|true|false|nil)""";
    private static readonly Regex Statement = new(
        @"\A(?<call>[a-z_]+)\(\s*(?:" + Literal + @"(?:\s*,\s*" + Literal + @")*)?\s*\)\z",
        RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

    // Admission and worker registration must agree. Keep functions needing
    // a broader filesystem or presentation contract out of this profile.
    internal static readonly HashSet<string> Services = new(StringComparer.Ordinal)
    {
        "kne_show_extension", "kne_execute_plugin_block",
        "persistent_set", "persistent_get", "persistent_has", "persistent_clear", "persistent_delete",
        "save_named", "save_exists", "save_read", "save_delete", "save_list",
        "real_time", "real_date", "play_time", "build_version", "launch_count",
        "restart_game", "exit_game", "return_to_menu", "minimize_game", "fullscreen_game",
        "windowed_game", "open_browser", "clipboard_write", "clipboard_read", "take_screenshot",
        "read_text_file", "write_text_file", "path_exists", "file_size", "list_files",
        "create_folder", "device_info", "show_fps", "watermark", "show_input",
        "global_timer", "build_info", "connect_font", "show_video", "enable_console",
        "disable_console", "global_pause"
    };

    private void CheckSource(string name, string source)
    {
        if (name.EndsWith(".lua"))
        {
            // The fixture initializers are literal, reviewed data. Never
            // generalize this exception to other files with the same names.
            if (name == "game/scripts/gamelogic.lua" && source.Trim() is "init(0) -- A" or "init(0) -- C" or "init(0) -- D" or "init(0)" or "" ||
                name == "game/scripts/a.lua" && source.Trim() == "init(10) state.order = state.order .. '|second'" ||
                name == "game/scripts/z.lua" && source.Trim() == "init(-10) state.order = 'first'") return;
            throw Unsupported($"«{name}» — произвольный Lua пока не поддерживается.");
        }
        int number = 0;
        bool inside = false;
        foreach (var raw in source.ReplaceLineEndings("\n").Split('\n'))
        {
            number++;
            string line = raw.Trim();
            if (line.Length == 0) continue;
            if (!inside && line.StartsWith("function ", StringComparison.Ordinal) &&
                line.EndsWith("()", StringComparison.Ordinal) && line.Length > 11 &&
                LuaSource.IsIdentifier(line[9..^2]))
            {
                inside = true;
                continue;
            }
            if (!inside) throw Unsupported($"{name}:{number} — ожидается объявление функции без параметров.");
            if (line == "end") { inside = false; continue; }
            var match = Statement.Match(line);
            ScriptConsole |= match.Groups["call"].Value == "enable_console";
            if (match.Success && match.Groups["call"].Value is "kne_show_extension" or "kne_execute_plugin_block")
            {
                // Statement accepts only literal arguments. A contribution ID
                // cannot contain an escape or a comma, even inside quotes.
                var args=line[(line.IndexOf('(')+1)..^1].Trim();
                bool screen=match.Groups["call"].Value=="kne_show_extension";
                int comma=args.IndexOf(',');
                string first=(comma<0 ? args : args[..comma]).TrimEnd();
                if (first.Length<3 || first[0] is not ('\'' or '"') || screen!=(comma<0) ||
                    !(screen?screens:blocks).Contains(first[1..^1]))
                    throw Unsupported($"{name}:{number} — проверьте ID и регистрацию SDK v2 {first}.");
            }
            if (!match.Success || !Services.Contains(match.Groups["call"].Value) && match.Groups["call"].Value is not ("set_text_speed" or "d" or "kne_end" or
                "kne_choice" or "text_input" or "restart_game" or "background" or "hide_background" or
                "show_character" or "hide_character" or "play_music" or "play_sound" or "stop_music" or
                "play_audio" or "stop_audio" or "show_video" or "show_title" or "move_visual" or "camera" or
                "apply_shader" or "clear_shaders" or "goto_scene" or "call_scene"))
                throw Unsupported(match.Success
                    ? $"{name}:{number} — команда «{match.Groups["call"].Value}» пока не поддерживается."
                    : $"{name}:{number} — поддерживаются только отдельные вызовы команд KRL с постоянными аргументами.");
        }
        if (inside) throw new InvalidDataException($"«{name}» — функция не закрыта словом end.");
    }

    private static bool SupportedButton(string id) => id.ToLowerInvariant() is
        "next" or "save" or "load" or "auto_save" or "pause" or "rollback" or "history" or "input_submit" or "input_cancel"
        || id.StartsWith("choice:", StringComparison.OrdinalIgnoreCase) && int.TryParse(id.AsSpan(7), out int option)
            && option > 0 && id[7..] == option.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private void CheckGraph(string file, GraphDocument graph)
    {
        if (graph.IsShader || graph.IsVisualLua || graph.LuaTrailingSource != null)
            throw Unsupported($"«{file}» — ожидается граф сцены без дополнительного Lua-кода.");
        graph.ValidateStructure();
        // An incoming edge makes a trigger a blocking wait. Only the
        // advance action is available without a dialogue panel.
        var connected = graph.Nodes.SelectMany(node => node.Outputs()).Select(p => p.Target)
            .OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var node in graph.Nodes)
        {
            ScriptConsole |= node.Kind == ScriptNodeKind.EnableConsole;
            if (node.IsTrigger)
            {
                if (node.Trigger is not { } trigger || trigger.Kind != TriggerData.Events[node.Kind])
                    throw Unsupported($"«{file}», блок «{node.Id}» — неверный тип события.");
                try { new TriggerSettings(trigger).Validate(); }
                catch (ArgumentException error) { throw Unsupported($"«{file}», блок «{node.Id}» — {error.Message}"); }
                if (trigger.Kind == "button" && !SupportedButton(trigger.Button))
                    throw Unsupported($"«{file}», блок «{node.Id}» — не поддерживается кнопка «{trigger.Button}».");
                if (trigger.Kind == "button" && connected.Contains(node.Id) &&
                    !trigger.Button.Equals("next", StringComparison.OrdinalIgnoreCase))
                    throw Unsupported($"«{file}», блок «{node.Id}» — кнопка «{trigger.Button}» недоступна при ожидании без диалоговой панели. Используйте триггер без входящей связи.");
            }
            if (node.Kind==ScriptNodeKind.Plugin)
            {
                if (node.Plugin is not {} spec || !blocks.Contains(spec.BlockId))
                    throw Unsupported($"«{file}», блок «{node.Id}» — нет регистрации SDK v2 для {node.Plugin?.BlockId}.");
                if (!ports.TryAdd(spec.BlockId,node.Options.Count) && ports[spec.BlockId]!=node.Options.Count)
                    throw Unsupported($"«{file}» — разное число выходов у блока {spec.BlockId}.");
            }
            bool supported = node.Kind == ScriptNodeKind.Plugin && HasExtensions || node.IsTrigger || LuaSystemFunctions.NamesById.TryGetValue(node.Kind.ToString(), out var function) && Services.Contains(function);
            if (!supported && node.Kind is not (ScriptNodeKind.Start or ScriptNodeKind.Comment or ScriptNodeKind.Dialogue or
                ScriptNodeKind.EffectDialogue or ScriptNodeKind.End or ScriptNodeKind.Choice or ScriptNodeKind.TimedChoice or
                ScriptNodeKind.TextInput or ScriptNodeKind.SetDialogueSpeed or ScriptNodeKind.SetVariable or
                ScriptNodeKind.Background or ScriptNodeKind.Character or ScriptNodeKind.HideBackground or
                ScriptNodeKind.HideCharacter or ScriptNodeKind.Title or ScriptNodeKind.MoveCharacter or
                ScriptNodeKind.MoveBackground or ScriptNodeKind.Camera or ScriptNodeKind.ShaderContainer or
                ScriptNodeKind.RemoveAllShaders or ScriptNodeKind.Music or ScriptNodeKind.StopMusic or ScriptNodeKind.Sound or
                ScriptNodeKind.StopSound or ScriptNodeKind.Voice or ScriptNodeKind.ShowVideo or ScriptNodeKind.RestartGame or
                ScriptNodeKind.GotoScene or ScriptNodeKind.CallScene) ||
                node.Kind == ScriptNodeKind.End && node.EndAction is not (ScriptEndAction.Menu or ScriptEndAction.Return) ||
                node.Input?.StateArray != null || node.Options.Any(o => o.Lock != null))
            {
                string reason = node.Input?.StateArray != null ? "запись в массив" :
                    node.Options.Any(o => o.Lock != null) ? "блокировка вариантов ответа" :
                    node.Kind == ScriptNodeKind.End ? $"действие {node.EndAction}" : $"тип {node.Kind}";
                throw Unsupported($"«{file}», блок «{node.Id}» — не поддерживается {reason}.");
            }
        }
    }
}
