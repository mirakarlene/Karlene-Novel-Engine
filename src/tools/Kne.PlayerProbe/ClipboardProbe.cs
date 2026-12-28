// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Runtime.InteropServices;
using Lidara.UI.Core;
using Lidara.UI.Platform.Windows;

namespace Kne.PlayerProbe;

// Run alone, before initializing SDL. A desktop on the interactive window
// station would still share the user's clipboard. Require a *new* station.
internal sealed class ClipboardProbe : IFrameReceiver
{
    public void Receive(UiFrame frame) { }

    internal static void Verify()
    {
        nint original = GetProcessWindowStation();
        nint previous = GetThreadDesktop(GetCurrentThreadId());
        nint station = CreateWindowStationW("KneProbe" + Guid.NewGuid().ToString("N"), 1, 0x2f, 0);
        if (station == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError());
        nint desktop = 0, hwnd = 0;
        try
        {
            if (!SetProcessWindowStation(station) || GetProcessWindowStation() != station || station == original)
                throw new InvalidOperationException("Private station not active");
            desktop = CreateDesktopW("Probe", 0, 0, 0, 0x1ff, 0);
            if (desktop == 0 || !SetThreadDesktop(desktop)) throw new InvalidOperationException("Private desktop unavailable");
            hwnd = CreateWindowExW(0, "STATIC", "", 0, 0, 0, 1, 1, 0, 0, 0, 0);
            if (hwnd == 0 || GetProcessWindowStation() != station) throw new InvalidOperationException("Private window unavailable");
            using var root = new UiRoot(new ClipboardProbe());
            using var bridge = new WindowsBridge(hwnd, root, action => action(), () => { });
            IUiClipboard clipboard = bridge;
            const string sample = "КНЕ · 日本語 🎮";
            if (!clipboard.Write(sample) || clipboard.Read() != sample || WindowsClipboard.Read(hwnd, sample.Length) != sample)
                throw new InvalidOperationException("Unicode roundtrip failed");
            try { WindowsClipboard.Read(hwnd, sample.Length - 1); throw new InvalidOperationException("Missing size bound"); }
            catch (InvalidDataException) { }
            Console.WriteLine("Isolated clipboard: Unicode and size limit passed.");
        }
        finally
        {
            if (hwnd != 0) DestroyWindow(hwnd);
            if (desktop != 0) { SetThreadDesktop(previous); CloseDesktop(desktop); }
            SetProcessWindowStation(original);
            CloseWindowStation(station);
        }
    }

    [DllImport("kernel32")] private static extern uint GetCurrentThreadId();
    [DllImport("user32")] private static extern nint GetProcessWindowStation();
    [DllImport("user32")] private static extern bool SetProcessWindowStation(nint station);
    [DllImport("user32")] private static extern bool CloseWindowStation(nint station);
    [DllImport("user32")] private static extern nint GetThreadDesktop(uint thread);
    [DllImport("user32")] private static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32")] private static extern bool CloseDesktop(nint desktop);
    [DllImport("user32")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint CreateWindowStationW(string name, uint flags, uint access, nint security);
    [DllImport("user32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CreateDesktopW(string name, nint device, nint mode, uint flags, uint access, nint security);
    [DllImport("user32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CreateWindowExW(uint ex, string cls, string name, uint style, int x, int y, int w,
        int h, nint parent, nint menu, nint module, nint data);
}
