// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
#if KNE_NATIVE_EDITOR
using Key = KNE.Graphics.Sdl.PhysicalKey;
using ModifierKeys = KNE.EditorHotkeys.ModifierKeys;
#else
using System.Windows.Input;
#endif

namespace KNE;

internal static class VideoSkipShortcut
{
    internal static (Key Key, ModifierKeys Modifiers) Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 60)
            throw new InvalidDataException("Укажите клавишу или сочетание для пропуска видео.");
        string shortcut = string.Join('+', value.Split('+', StringSplitOptions.TrimEntries));
        if (shortcut.Equals("Esc", StringComparison.OrdinalIgnoreCase)) return (Key.Escape, ModifierKeys.None);
        if (shortcut.Equals("Space", StringComparison.OrdinalIgnoreCase)) return (Key.Space, ModifierKeys.None);
        if (shortcut.Equals("Enter", StringComparison.OrdinalIgnoreCase)) return (Key.Enter, ModifierKeys.None);
        var (key, modifiers) = EditorHotkeys.Parse(shortcut);
        if (modifiers.HasFlag(ModifierKeys.Windows) || (key, modifiers) is
            (Key.F4, ModifierKeys.Alt) or (Key.Escape, ModifierKeys.Control | ModifierKeys.Shift))
            throw new InvalidDataException("Это сочетание используется Windows.");
        return (key, modifiers);
    }
}
