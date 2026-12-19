// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

public sealed record SystemCommand(IReadOnlyList<string> Parameters, string Result);

public static class SystemCommands
{
    public static IReadOnlyDictionary<ScriptNodeKind, SystemCommand> All { get; } = new Dictionary<ScriptNodeKind, SystemCommand>
    {
        [ScriptNodeKind.PersistentSet] = new(["key", "value"], ""),
        [ScriptNodeKind.PersistentGet] = new(["key"], "state"),
        [ScriptNodeKind.PersistentHas] = new(["key"], "state"),
        [ScriptNodeKind.PersistentClear] = new([], ""),
        [ScriptNodeKind.PersistentDelete] = new(["key"], ""),
        [ScriptNodeKind.SaveNamed] = new(["slot"], ""),
        [ScriptNodeKind.SaveExists] = new(["slot"], "state"),
        [ScriptNodeKind.SaveRead] = new(["slot", "key"], "state"),
        [ScriptNodeKind.SaveDelete] = new(["slot"], ""),
        [ScriptNodeKind.SaveList] = new([], "list"),
        [ScriptNodeKind.RealTime] = new([], "state"),
        [ScriptNodeKind.RealDate] = new(["format"], "state"),
        [ScriptNodeKind.PlayTime] = new([], "state"),
        [ScriptNodeKind.BuildVersion] = new([], "state"),
        [ScriptNodeKind.LaunchCount] = new([], "state"),
        [ScriptNodeKind.RestartGame] = new([], ""),
        [ScriptNodeKind.ExitGame] = new([], ""),
        [ScriptNodeKind.MainMenu] = new([], ""),
        [ScriptNodeKind.MinimizeGame] = new([], ""),
        [ScriptNodeKind.FullscreenGame] = new([], ""),
        [ScriptNodeKind.WindowedGame] = new([], ""),
        [ScriptNodeKind.OpenBrowser] = new(["url"], ""),
        [ScriptNodeKind.ClipboardWrite] = new(["text"], ""),
        [ScriptNodeKind.ClipboardRead] = new([], "state"),
        [ScriptNodeKind.Screenshot] = new(["path"], "state"),
        [ScriptNodeKind.FileRead] = new(["path"], "state"),
        [ScriptNodeKind.FileWrite] = new(["path", "text", "mode"], ""),
        [ScriptNodeKind.PathExists] = new(["path"], "state"),
        [ScriptNodeKind.FileSize] = new(["path", "unit"], "state"),
        [ScriptNodeKind.FileList] = new(["path"], "list"),
        [ScriptNodeKind.DirectoryCreate] = new(["path"], ""),
        [ScriptNodeKind.ProjectPath] = new([], "state"),
        [ScriptNodeKind.FreezeScan] = new(["unfreeze", "seconds"], "state"),
        [ScriptNodeKind.DeviceInfo] = new([], "state"),
        [ScriptNodeKind.ShowFps] = new(["visible"], ""),
        [ScriptNodeKind.Watermark] = new(["text", "position", "opacity"], ""),
        [ScriptNodeKind.ShowInput] = new(["visible"], ""),
        [ScriptNodeKind.GlobalTimer] = new(["action", "clock_format"], ""),
        [ScriptNodeKind.BuildInfo] = new([], "state"),
        [ScriptNodeKind.ConnectFont] = new(["font_path", "alias"], ""),
        [ScriptNodeKind.ShowVideo] = new(["video_path", "video_mode", "video_x", "video_y", "video_width", "video_height", "video_allow_skip", "video_skip_key"], ""),
        [ScriptNodeKind.EnableConsole] = new([], ""),
        [ScriptNodeKind.DisableConsole] = new([], ""),
        [ScriptNodeKind.GlobalPause] = new(["seconds", "allow_test_resume"], ""),
    }.AsReadOnly();

    public static IReadOnlyList<string> VideoParameters(IReadOnlyDictionary<string, LogicOperand>? args) =>
        (args?.GetValueOrDefault("video_mode")?.Value ?? "fullscreen") switch
        {
            "fullscreen" => ["video_path"],
            "area" => ["video_path", "video_x", "video_y", "video_width", "video_height"],
            _ => throw new ArgumentException("Выберите полноэкранный режим или область видео.")
        };

    public static bool CanSkipVideo(IReadOnlyDictionary<string, LogicOperand>? args) =>
        (args?.GetValueOrDefault("video_allow_skip")?.Value ?? "true") == "true";

    public static string VideoKey(IReadOnlyDictionary<string, LogicOperand>? args) =>
        args?.GetValueOrDefault("video_skip_key")?.Value ?? "Escape";

    public static bool EndsSession(ScriptNodeKind kind) => kind is ScriptNodeKind.RestartGame or ScriptNodeKind.ExitGame or ScriptNodeKind.MainMenu;

    public static string Default(string parameter) => parameter switch
    {
        "key" => "player_name",
        "slot" => "BeforeChapter3",
        "format" => "dd.MM.yyyy",
        "mode" => "write",
        "unit" => "bytes",
        "unfreeze" => "left",
        "seconds" => "5",
        "visible" or "video_allow_skip" => "true",
        "allow_test_resume" => "false",
        "video_skip_key" => "Escape",
        "opacity" => "100",
        "position" => "top_right",
        "action" => "show",
        "clock_format" => "HH:mm:ss",
        "alias" => "dialogue_font",
        "path" => ".",
        "video_path" => "game/video/intro.mp4",
        "video_mode" => "fullscreen",
        "video_x" or "video_y" => "0",
        "video_width" => "640",
        "video_height" => "360",
        _ => ""
    };
    public static LogicOperand DefaultOperand(string parameter) =>
        new(parameter switch
        {
            "seconds" or "opacity" or "video_x" or "video_y" or "video_width" or "video_height" => "number",
            "visible" or "video_allow_skip" or "allow_test_resume" => "boolean",
            _ => "string"
        }, Default(parameter));
}
