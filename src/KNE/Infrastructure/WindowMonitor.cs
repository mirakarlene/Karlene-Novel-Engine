// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace KNE;

internal static class WindowMonitor
{
    internal static Rect WorkAreaFor(Window editor)
    {
        var source = PresentationSource.FromVisual(editor);
        nint monitor = MonitorFromWindow(new WindowInteropHelper(editor).Handle, 2); // MONITOR_DEFAULTTONEAREST
        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        var area = SystemParameters.WorkArea;
        if (monitor != 0 && GetMonitorInfo(monitor, ref info) != 0 && source?.CompositionTarget is { } target)
        {
            var scale = target.TransformFromDevice;
            area = new Rect(scale.Transform(new Point(info.Work.Left, info.Work.Top)),
                scale.Transform(new Point(info.Work.Right, info.Work.Bottom)));
        }

        return area;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { internal uint Size; internal NativeRect Monitor, Work; internal uint Flags; }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", ExactSpelling = true)]
    private static extern int GetMonitorInfo(nint monitor, ref MonitorInfo info);
}
