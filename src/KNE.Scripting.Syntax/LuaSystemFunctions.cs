// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.ObjectModel;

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
    private static readonly HashSet<string> RequiresConsent = new(StringComparer.Ordinal);

    static LuaSystemFunctions()
    {
        // Stable symbolic IDs keep graph types and their numeric layout out
        // of the syntax assembly. Build all indexes from this one table.
        // Keep the worker's first scan cheap. These small indexes do not
        // require loading the frozen collection implementation at startup.
        var byId = new Dictionary<string, string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var fileOperations = new HashSet<string>(StringComparer.Ordinal);
        void Add(string id, string name, Access access = Access.None)
        {
            byId.Add(id, name);
            if (!names.Add(name)) throw new InvalidOperationException(name);
            if (access == Access.File) fileOperations.Add(name);
            if (access != Access.None) RequiresConsent.Add(name);
        }

        Add("PersistentSet", "persistent_set");
        Add("PersistentGet", "persistent_get");
        Add("PersistentHas", "persistent_has");
        Add("PersistentClear", "persistent_clear");
        Add("PersistentDelete", "persistent_delete");
        Add("SaveNamed", "save_named");
        Add("SaveExists", "save_exists");
        Add("SaveRead", "save_read");
        Add("SaveDelete", "save_delete");
        Add("SaveList", "save_list");
        Add("RealTime", "real_time");
        Add("RealDate", "real_date");
        Add("PlayTime", "play_time");
        Add("BuildVersion", "build_version");
        Add("LaunchCount", "launch_count");
        Add("RestartGame", "restart_game");
        Add("ExitGame", "exit_game");
        Add("MainMenu", "return_to_menu");
        Add("MinimizeGame", "minimize_game");
        Add("FullscreenGame", "fullscreen_game");
        Add("WindowedGame", "windowed_game");
        Add("OpenBrowser", "open_browser");
        Add("ClipboardWrite", "clipboard_write");
        Add("ClipboardRead", "clipboard_read");
        Add("Screenshot", "take_screenshot");
        Add("FileRead", "read_text_file", Access.File);
        Add("FileWrite", "write_text_file", Access.File);
        Add("PathExists", "path_exists", Access.File);
        Add("FileSize", "file_size", Access.File);
        Add("FileList", "list_files", Access.File);
        Add("DirectoryCreate", "create_folder", Access.File);
        Add("ProjectPath", "project_path", Access.Permission);
        Add("FreezeScan", "freeze_and_scan", Access.Permission);
        Add("DeviceInfo", "device_info");
        Add("ShowFps", "show_fps");
        Add("Watermark", "watermark");
        Add("ShowInput", "show_input");
        Add("GlobalTimer", "global_timer");
        Add("BuildInfo", "build_info");
        Add("ConnectFont", "connect_font");
        Add("ShowVideo", "show_video");
        Add("EnableConsole", "enable_console");
        Add("DisableConsole", "disable_console");
        Add("GlobalPause", "global_pause");

        NamesById = new ReadOnlyDictionary<string, string>(byId);
        Names = new ReadOnlySet<string>(names);
        FileOperations = new ReadOnlySet<string>(fileOperations);
    }

    public static bool UsesFileSystem(string function) => RequiresConsent.Contains(function);
}
