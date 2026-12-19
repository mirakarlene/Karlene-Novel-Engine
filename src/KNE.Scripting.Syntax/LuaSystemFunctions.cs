// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Frozen;

namespace KNE;

/// <summary>System calls recognized by the lexer, the opening scan and the graph compiler.</summary>
public static class LuaSystemFunctions
{
    // ProjectPath and FreezeScan require consent, but unlike the six path
    // operations they are handled outside the player's file dispatcher.
    private enum Access { None, Permission, File }

    public static IReadOnlyDictionary<string, string> NamesById { get; }
    public static IReadOnlySet<string> Names { get; }
    public static IReadOnlySet<string> FileOperations { get; }
    private static readonly FrozenSet<string> RequiresConsent;

    static LuaSystemFunctions()
    {
        // Stable symbolic IDs keep graph types and their numeric layout out
        // of the syntax assembly. Build all indexes from this one table.
        var calls = new Dictionary<string, (string Name, Access Access)>(StringComparer.Ordinal)
        {
            ["PersistentSet"] = ("persistent_set", Access.None),
            ["PersistentGet"] = ("persistent_get", Access.None),
            ["PersistentHas"] = ("persistent_has", Access.None),
            ["PersistentClear"] = ("persistent_clear", Access.None),
            ["PersistentDelete"] = ("persistent_delete", Access.None),
            ["SaveNamed"] = ("save_named", Access.None),
            ["SaveExists"] = ("save_exists", Access.None),
            ["SaveRead"] = ("save_read", Access.None),
            ["SaveDelete"] = ("save_delete", Access.None),
            ["SaveList"] = ("save_list", Access.None),
            ["RealTime"] = ("real_time", Access.None),
            ["RealDate"] = ("real_date", Access.None),
            ["PlayTime"] = ("play_time", Access.None),
            ["BuildVersion"] = ("build_version", Access.None),
            ["LaunchCount"] = ("launch_count", Access.None),
            ["RestartGame"] = ("restart_game", Access.None),
            ["ExitGame"] = ("exit_game", Access.None),
            ["MainMenu"] = ("return_to_menu", Access.None),
            ["MinimizeGame"] = ("minimize_game", Access.None),
            ["FullscreenGame"] = ("fullscreen_game", Access.None),
            ["WindowedGame"] = ("windowed_game", Access.None),
            ["OpenBrowser"] = ("open_browser", Access.None),
            ["ClipboardWrite"] = ("clipboard_write", Access.None),
            ["ClipboardRead"] = ("clipboard_read", Access.None),
            ["Screenshot"] = ("take_screenshot", Access.None),
            ["FileRead"] = ("read_text_file", Access.File),
            ["FileWrite"] = ("write_text_file", Access.File),
            ["PathExists"] = ("path_exists", Access.File),
            ["FileSize"] = ("file_size", Access.File),
            ["FileList"] = ("list_files", Access.File),
            ["DirectoryCreate"] = ("create_folder", Access.File),
            ["ProjectPath"] = ("project_path", Access.Permission),
            ["FreezeScan"] = ("freeze_and_scan", Access.Permission),
            ["DeviceInfo"] = ("device_info", Access.None),
            ["ShowFps"] = ("show_fps", Access.None),
            ["Watermark"] = ("watermark", Access.None),
            ["ShowInput"] = ("show_input", Access.None),
            ["GlobalTimer"] = ("global_timer", Access.None),
            ["BuildInfo"] = ("build_info", Access.None),
            ["ConnectFont"] = ("connect_font", Access.None),
            ["ShowVideo"] = ("show_video", Access.None),
            ["EnableConsole"] = ("enable_console", Access.None),
            ["DisableConsole"] = ("disable_console", Access.None),
            ["GlobalPause"] = ("global_pause", Access.None),
        };
        NamesById = calls.ToFrozenDictionary(pair => pair.Key, pair => pair.Value.Name, StringComparer.Ordinal);
        Names = calls.Values.Select(call => call.Name).ToFrozenSet(StringComparer.Ordinal);
        FileOperations = calls.Values.Where(call => call.Access == Access.File)
            .Select(call => call.Name).ToFrozenSet(StringComparer.Ordinal);
        RequiresConsent = calls.Values.Where(call => call.Access != Access.None)
            .Select(call => call.Name).ToFrozenSet(StringComparer.Ordinal);
    }

    public static bool UsesFileSystem(string function) => RequiresConsent.Contains(function);
}
