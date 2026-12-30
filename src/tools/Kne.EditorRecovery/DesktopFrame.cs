// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;

namespace Kne.EditorRecovery;

internal static partial class Recovery
{
    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern bool ClientToScreen(nint window,[In,Out] int[] point);
    [DllImport("user32")] private static extern bool GetWindowRect(nint window,[Out] int[] area);
    [DllImport("user32")] private static extern bool SetWindowPos(nint window,nint above,int x,int y,int w,int h,uint flags);
    [DllImport("user32")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32")] private static extern nint WindowFromPoint(long xy);
    [DllImport("user32")] private static extern nint GetAncestor(nint window,uint flag);
    [DllImport("user32")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32")] private static extern int ReleaseDC(nint hwnd,nint dc);
    [DllImport("gdi32")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] private static extern nint CreateDIBSection(nint dc,int[] info,uint usage,out nint pixels,nint section,uint offset);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc,nint bitmap);
    [DllImport("gdi32")] private static extern bool BitBlt(nint dc,int x,int y,int w,int h,nint from,int left,int top,uint operation);
    [DllImport("gdi32")] private static extern bool GdiFlush();
    [DllImport("dwmapi")] private static extern int DwmFlush();

    private static void PositionClient(nint window,int w,int h)
    {
        int[] rect=new int[4],pos=new int[2];
        Check(GetWindowRect(window,rect) && ClientToScreen(window,pos),"Window position");
        Check(SetWindowPos(window,0,(GetSystemMetrics(0)-w)/2+rect[0]-pos[0],
            (GetSystemMetrics(1)-h)/2+rect[1]-pos[1],0,0,1),"Centre test window");
    }

    private static void DesktopFrame(string root,string name,nint window,int w,int h)
    {
        // Only the explicit desktop route reads physical pixels. Discard a
        // frame if focus, size, origin or window ownership changes mid-copy.
        int[] Origin()
        {
            int[] p=new int[2],rect=new int[4];
            Check(GetForegroundWindow()==window && ClientToScreen(window,p) && GetClientRect(window,rect)
                && rect[2]==w && rect[3]==h && p[0]>=0 && p[1]>=0 && p[0]+w<=GetSystemMetrics(0)
                && p[1]+h<=GetSystemMetrics(1),"Client not foreground or out of bounds");
            for (int y=0;y<h;y+=32)
                for (int x=0;x<w;x+=32)
                    Check(GetAncestor(WindowFromPoint(((long)(p[1]+y)<<32)|(uint)(p[0]+x)),2)==window,"Occluded client");
            return p;
        }
        Marshal.ThrowExceptionForHR(DwmFlush());
        var pos=Origin();
        var data=new byte[checked(w*h*4)];
        nint screen=GetDC(0),dc=CreateCompatibleDC(screen),old=0;
        var bitmap=CreateDIBSection(screen,[40,w,-h,0x200001,0,0,0,0,0,0],0,out var pixels,0,0);
        try
        {
            Check(screen!=0 && dc!=0 && bitmap!=0 && pixels!=0,"Desktop bitmap");
            old=SelectObject(dc,bitmap);
            Check(old!=0 && BitBlt(dc,0,0,w,h,screen,pos[0],pos[1],0xcc0020) && GdiFlush(),"Client copy");
            Check(pos.SequenceEqual(Origin()),"Client moved");
            Marshal.Copy(pixels,data,0,data.Length);
        }
        finally
        {
            if (old!=0) SelectObject(dc,old);
            if (bitmap!=0) DeleteObject(bitmap);
            if (dc!=0) DeleteDC(dc);
            if (screen!=0) ReleaseDC(0,screen);
        }
        SavePixels(root,name,data,w,h);
    }
}
