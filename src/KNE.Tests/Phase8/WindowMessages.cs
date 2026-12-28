// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST || KNE_LIDARA_EXPORT
using System.Runtime.InteropServices;

namespace KNE.Tests.Phase8;

// Export-only builds exercise the installed player without compiling the
// editor's SDL test harness. Only the target HWND is needed for input.
internal static class WindowMessages
{
    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    internal static extern bool Post(nint hwnd, uint message, nuint key, nint data);
}
#endif
