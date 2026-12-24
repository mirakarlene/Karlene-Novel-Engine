// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;

namespace Lidara.UI.Platform.Windows;

// The HWND is borrowed from the host. An IMM context must be released on
// the same thread for the same HWND, never from a finalizer.
internal static partial class Native
{
    [StructLayout(LayoutKind.Sequential)] internal struct Point { internal int X, Y; }
    [StructLayout(LayoutKind.Sequential)] internal struct Rect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] internal struct Candidate
    {
        internal uint Index, Style;
        internal Point Position;
        internal Rect Area;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Composition
    {
        internal uint Style;
        internal Point Position;
        internal Rect Area;
    }

    [LibraryImport("user32.dll")] internal static partial nint SetFocus(nint hwnd);
    [LibraryImport("user32.dll")] internal static partial short GetKeyState(int key);
    [LibraryImport("user32.dll")] internal static partial nint GetCapture();
    [LibraryImport("user32.dll")] internal static partial nint SetCapture(nint hwnd);
    [LibraryImport("user32.dll")] internal static partial int ReleaseCapture();
    [LibraryImport("user32.dll")] internal static partial int ClientToScreen(nint hwnd, ref Point point);

    [LibraryImport("imm32.dll")] internal static partial nint ImmGetContext(nint hwnd);
    [LibraryImport("imm32.dll")] internal static partial int ImmReleaseContext(nint hwnd, nint context);
    [LibraryImport("imm32.dll")] internal static partial int ImmNotifyIME(nint context, uint action, uint index, uint value);
    [LibraryImport("imm32.dll")] internal static partial int ImmSetCandidateWindow(nint context, ref Candidate candidate);
    [LibraryImport("imm32.dll")] internal static partial int ImmSetCompositionWindow(nint context, ref Composition composition);
    [LibraryImport("imm32.dll")] internal static partial int ImmGetCompositionStringW(nint context, uint flag, [Out] byte[]? data, uint length);
}
