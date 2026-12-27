// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Backends;

namespace KNE.Tests.Phase9;

internal sealed class PreviewCapture(OutputMode api) : OutputDiagnostics(api, new(), new(), false, true)
{
    internal override void OnStep(string name) { }
    internal override OutputLoss? Loss(string stage) => null;
    internal override bool Refresh(string stage) => false;
}

// Only the test can borrow the renderer's HWND. Never present it as a
// separate window. HwndHost owns positioning, SDL still owns destruction.
internal sealed class PreviewChild(nint hwnd) : HwndHost
{
    private const int StyleIndex = -16;
    private nint previous;

    internal int Paints { get; private set; }

    protected override nint WndProc(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x000F) Paints++; // WM_PAINT
        return base.WndProc(window, message, wParam, lParam, ref handled);
    }

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        previous = GetWindowLongPtrW(hwnd, StyleIndex);
        // WS_CHILD | WS_CLIPSIBLINGS | WS_CLIPCHILDREN. A popup style would
        // escape the bounds of the editor and lose its tab/focus ownership.
        SetWindowLongPtrW(hwnd, StyleIndex, 0x46000000);
        SetParent(hwnd, parent.Handle);
        if (GetParent(hwnd) != parent.Handle)
        {
            SetWindowLongPtrW(hwnd, StyleIndex, previous);
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        ShowWindow(hwnd, 4); // SW_SHOWNOACTIVATE
        return new HandleRef(this, hwnd);
    }

    protected override void DestroyWindowCore(HandleRef child)
    {
        ShowWindow(hwnd, 0);
        SetParent(hwnd, 0);
        SetWindowLongPtrW(hwnd, StyleIndex, previous);
    }

    [DllImport("user32")] private static extern nint GetWindowLongPtrW(nint window, int index);
    [DllImport("user32")] private static extern nint SetWindowLongPtrW(nint window, int index, nint value);
    [DllImport("user32", SetLastError = true)] private static extern nint SetParent(nint window, nint parent);
    [DllImport("user32")] internal static extern nint GetParent(nint window);
    [DllImport("user32")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32")] internal static extern nint ChildWindowFromPointEx(nint window, System.Drawing.Point point, uint flags);
    [DllImport("user32")] internal static extern nint MonitorFromWindow(nint hwnd, uint flags);
}
#endif
