// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json;
using NLua;

namespace KNE.Player.Native;

internal sealed partial class StorySession
{
    private SceneSnapshot visuals = SceneSnapshot.Empty;
    private long revision;

    private static StorySnapshot Dialogue(StorySnapshot next, LuaTable table)
    {
        double? remaining = table["remaining"] is { } time ? Convert.ToDouble(time) : null;
        bool fromEnd = table["reveal_from_end"] as bool? != false;
        var reveal = table["reveal_count"] is { } count
            ? new DialogueReveal(Convert.ToInt32(table["reveal_from"]), Convert.ToInt32(count),
                Convert.ToDouble(table["seconds"]), fromEnd) : null;
        int? visible = reveal?.VisibleAt(remaining ?? reveal.Duration);
        if (visible == null && table["reveal_visible"] is { } countVisible) visible = Convert.ToInt32(countVisible);
        return next with
        {
            TextEffect = table["effect"] is string fx ? JsonSerializer.Deserialize<TextEffectData>(fx, Settings) : null,
            RemainingSeconds = remaining, Reveal = reveal,
            IsSkippable = table["skippable"] as bool? != false, WaitForKey = table["wait_for_key"] is true,
            VisibleSuffix = fromEnd ? visible : null, VisiblePrefix = fromEnd ? null : visible
        };
    }

    private void BindScene(LuaMachine lua)
    {
        lua.Register(this, nameof(Enter), "kne_scene_enter", true);
        lua.Register(this, nameof(Visual), "kne_script_api", true);
        lua.DoString("""
            function apply_shader(path, enabled)
                kne_script_api("apply_shader", table.pack(path, enabled ~= false))
            end
            function clear_shaders() kne_script_api("clear_shaders", {}) end
            """, "KNE native scene");
    }

    public string Enter(string file, string name, long visit)
    {
        visuals = visuals with { Scene = new(file, name, visit, project.Scene(file, name)) };
        return "";
    }

    public string Visual(string command, LuaTable args)
    {
        using (args)
        {
            string Text(int index) => args[index] as string ?? "";
            double Number(int index)
            {
                double n = Convert.ToDouble(args[index]);
                return double.IsFinite(n) ? n : throw new InvalidDataException(command);
            }
            string path = Text(1);
            ++revision;
            visuals = command switch
            {
                "show_input" when args[1] is bool input => visuals with { InputVisible = input },
                "show_fps" when args[1] is bool fps => visuals with { FpsVisible = fps },
                "watermark" => Mark(path, Text(2), args[3] == null ? 100 : Number(3)),
                "global_timer" => Timer(path, Text(2), Number(3)),
                "connect_font" when project.FontFiles.Contains(path) && Text(2).Length <= 80 &&
                    LuaSource.IsIdentifier(Text(2)) && (visuals.Fonts.Count < 128 || visuals.Fonts.ContainsKey(Text(2))) =>
                    visuals with { Fonts = visuals.Fonts.SetItem(Text(2),path) },
                "background" => visuals with { Background = path.Length == 0 ? null : path, BackgroundsCleared = false },
                "hide_background" => visuals with { Background = null, BackgroundsCleared = true },
                "show_character" => visuals with { Character = path, Position = Text(2) is "" ? "center" : Text(2) },
                "hide_character" => visuals with { Character = null },
                "show_title" => visuals with { Title = path },
                "move_visual" when path == "sprite" => visuals with { CharacterMotion = new(Number(2), Number(3), Number(4), revision) },
                "move_visual" when path == "background" => visuals with { BackgroundMotion = new(Number(2), Number(3), Number(4), revision) },
                "camera" => visuals with { Camera = new(Number(1), Number(2), Number(3), Number(4), revision) },
                "apply_shader" when project.Shaders.ContainsKey(path) => visuals with
                    { Shaders = args[2] is false ? visuals.Shaders.Remove(path) : visuals.Shaders.Remove(path).Add(path) },
                "clear_shaders" => visuals with { Shaders = [] },
                "play_audio" => Audio(path, Text(2), args[3] is true),
                "play_music" => Audio("music", path, args[2] is not false),
                "play_sound" => Audio("sfx", path, false),
                "stop_music" => Audio("music", null, false),
                "stop_audio" => Audio(path, null, false),
                _ => throw new InvalidDataException("Команда сцены недоступна: " + command)
            };
            return "";
        }
    }

    private SceneSnapshot Mark(string text, string position, double opacity)
    {
        if (position == "") position = "top_right";
        if (text.Length > 16000 || opacity is < 0 or > 100 || position is not
            ("top_left" or "top_center" or "top_right" or "center_left" or "center" or "center_right" or
             "bottom_left" or "bottom_center" or "bottom_right")) throw new InvalidDataException("Параметры водяного знака.");
        return visuals with { Watermark = text == "" ? null : new(Inline(text),position,opacity/100) };
    }

    private SceneSnapshot Timer(string action, string format, double now)
    {
        if (format == "") format = "HH:mm:ss";
        if (format is not ("HH:mm:ss" or "mm:ss:fff")) throw new InvalidDataException("Формат таймера.");
        var previous = visuals.GlobalTimer;
        return visuals with
        {
            GlobalTimer = action switch
            {
                "show" => new(true,format,previous?.StartSeconds ?? now),
                "hide" => previous is null ? null : previous with { Visible = false },
                "reset" => new(previous?.Visible ?? true,format,now),
                _ => throw new InvalidDataException("Действие таймера.")
            }
        };
    }

    private SceneSnapshot Audio(string channel, string? path, bool loop)
    {
        if (path != null && !project.Media.Contains(path)) throw new FileNotFoundException(path);
        var tracks = visuals.AudioChannels.Where(c => c.Channel != channel).ToList();
        if (path != null) tracks.Add(new(channel, path, loop, 1, revision));
        if (tracks.Count > 32) throw new InvalidDataException("Слишком много каналов.");
        return visuals with { AudioChannels = [.. tracks] };
    }
}
