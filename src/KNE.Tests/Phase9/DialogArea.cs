// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Runtime.InteropServices;

namespace KNE.Tests.Phase9;

// SDL_SetWindowSize keeps the previous top edge. Re-center growing dialogs
// inside the owner's monitor, accounting for the non-client area and taskbar.
internal static class DialogArea
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left,Top,Right,Bottom;
        public readonly int Width=>Right-Left;
        public readonly int Height=>Bottom-Top;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorArea
    {
        public int Size;
        public Rect Monitor,Work;
        public int Flags;
    }
    [DllImport("user32")] private static extern nint MonitorFromWindow(nint hwnd,uint flags);
    [DllImport("user32")] private static extern bool GetMonitorInfoW(nint monitor,ref MonitorArea info);
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd,out Rect rect);
    [DllImport("user32")] private static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int w,int h,uint flags);

    private static Rect Work(nint owner)
    {
        var info=new MonitorArea{Size=Marshal.SizeOf<MonitorArea>()};
        return GetMonitorInfoW(MonitorFromWindow(owner,2),ref info)?info.Work:default;
    }
    internal static int AvailableHeight(nint owner,double scale)
    {
        int pixels=Work(owner).Height;
        return pixels>0 ? (int)(pixels/scale)-56 : 520;
    }
    internal static void Place(nint owner,nint child)
    {
        var area=Work(owner);
        if(area.Height<=0 || !GetWindowRect(owner,out var parent) || !GetWindowRect(child,out var box)) return;
        int x=Math.Max(area.Left,Math.Min(parent.Left+(parent.Width-box.Width)/2,area.Right-box.Width));
        int y=Math.Max(area.Top,Math.Min(parent.Top+(parent.Height-box.Height)/2,area.Bottom-box.Height));
        const uint noSize=1,noZOrder=4,noActivate=16;
        SetWindowPos(child,0,x,y,0,0,noSize|noZOrder|noActivate);
    }
}
#endif
