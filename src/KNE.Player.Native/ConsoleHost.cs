// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using KNE.Graphics.Sdl;
using SDL;

namespace KNE;

// ConsoleKey and SDL use different names for e.g. Return and digits.
// Compare physical shortcut keys independently of the current text layout.
internal static class GameConsoleShortcut
{
    internal static bool Matches(ConsoleKeyInfo input, string shortcut) =>
        Matches(input.Key.ToString(), shortcut, input.Modifiers.HasFlag(ConsoleModifiers.Control),
            input.Modifiers.HasFlag(ConsoleModifiers.Alt), input.Modifiers.HasFlag(ConsoleModifiers.Shift));

    internal static bool Matches(WindowInput input, string shortcut)
    {
        if (input.Repeat || input.Win || input.Action != WindowAction.Key) return false;
        string key = ((SDL_Scancode)input.ScanCode).ToString().Replace("SDL_SCANCODE_", "");
        if (key.Length == 1 && char.IsDigit(key[0])) key = "D" + key;
        return Matches(key, shortcut, input.Control, input.Alt, input.Shift);
    }

    private static bool Matches(string key, string shortcut, bool ctrl, bool alt, bool shift)
    {
        string[] parts = shortcut.ToUpperInvariant().Split('+', StringSplitOptions.TrimEntries);
        static string Normal(string key) => key.ToUpperInvariant() switch
        {
            "RETURN" => "ENTER", "BACKSPACE" => "BACK", "SPACEBAR" => "SPACE",
            "PRIOR" => "PAGEUP", "NEXT" => "PAGEDOWN", "GRAVE" => "OEM3", var value => value
        };
        return (parts.Contains("CTRL") || parts.Contains("CONTROL")) == ctrl && parts.Contains("ALT") == alt &&
            parts.Contains("SHIFT") == shift && Normal(parts[^1]) == Normal(key);
    }
}

internal static class EngineLaunch
{
    internal static ProcessStartInfo CreateStartInfo(params string[] args)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(info.FileName).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
            info.ArgumentList.Add(typeof(EngineLaunch).Assembly.Location);
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return info;
    }
}
