// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using KNE.Editor.UI;

namespace KNE;

internal sealed partial class Workspace
{
    private TestingTab? testing;

    private readonly Dictionary<Process,Document> awaitingPreview=[];

    private bool StillSelected(Document document) =>
        session.ActiveDocument==document && Panel.Code?.View==document.View;

    private void CancelPending(Process game)
    {
        awaitingPreview.Remove(game);
        games.Remove(game);
        try { game.StandardInput.Close(); } catch(IOException) { }
    }

    private async Task ReadPreview(Process game)
    {
        while (await game.StandardOutput.ReadLineAsync().ConfigureAwait(false) is {} line)
        {
            if (line.StartsWith("ready ",StringComparison.Ordinal))
            {
                post(()=>
                {
                    // A path may be reopened as a new document while the old
                    // player is starting. Never accept it by path alone.
                    if (!awaitingPreview.Remove(game,out var document) || game.HasExited) return;
                    if (!StillSelected(document)) { CancelPending(game); return; }
                    try { game.StandardInput.WriteLine("show"); } catch(IOException) { }
                });
                continue;
            }
            if (!line.StartsWith("surface ",StringComparison.Ordinal) || !nint.TryParse(line.AsSpan(8),out var hwnd)) continue;
            post(()=>
            {
                if (testing?.Process!=game || game.HasExited) return;
                try { testing.Attach(hwnd,window.Handle); }
                catch (Win32Exception error) { CloseTesting(); Mount(); Notify(error.Message); }
            });
        }
    }

    private void CloseTesting()
    {
        if (testing is not {} old) return;
        testing=null;
        if (Panel.Testing==old.Id) Panel.ShowFiles();
        old.Hide();
        try { old.Process.StandardInput.Close(); } catch(IOException) { }
    }

    // Modal loops own the SDL event queue as well. Discard input addressed
    // to the inspector now, before another graph can receive it. The player
    // has its own message pump and needs a native input barrier.
    private void PumpBlockedWorkspace()
    {
        testing?.EnableInput(false);
        window.Pump();
        propertiesWindow?.Pump();
    }

    internal void UpdateTesting()
    {
        // Once the first frame is accepted a separate preview is independent.
        // An embedded one remains attached but hidden on the other tabs.
        if (awaitingPreview.Count!=0)
            foreach (var (game,document) in awaitingPreview.ToArray())
                if (!StillSelected(document)) CancelPending(game);
        if (testing is not {} tab) return;
        if (!tab.Accepted && Panel.Testing!=tab.Id) { CloseTesting(); Mount(); return; }
        try { tab.Update(Panel); }
        catch (Win32Exception error) { CloseTesting(); Mount(); Notify(error.Message); }
    }

    // One HWND owned by the preview process renders both game and controls.
    // The editor never copies a frame or forwards global input to the game.
    private sealed class TestingTab(Process process)
    {
        internal readonly string Id="testing:"+Guid.NewGuid().ToString("N");
        internal Process Process=>process;
        private nint child;
        private bool shown;
        internal bool Accepted { get; private set; }
        private long revision=-1;

        private bool Owns(nint handle)=>handle!=0 && !process.HasExited &&
            GetWindowThreadProcessId(handle,out uint pid)!=0 && pid==process.Id;

        internal void Attach(nint handle,nint parent)
        {
            // The pipe can outlive a closed tab and HWND values are reusable.
            if (!Owns(handle) || child==handle) return;
            Hide();
            // WS_CHILD | WS_CLIPSIBLINGS | WS_CLIPCHILDREN, without caption.
            if (SetWindowLongPtrW(handle,-16,0x46000000)==0 && Marshal.GetLastWin32Error()!=0)
                throw new Win32Exception();
            SetParent(handle,parent);
            if (GetParent(handle)!=parent) throw new Win32Exception();
            child=handle;
            revision=-1;
        }

        internal void EnableInput(bool enabled)
        {
            if (shown && Owns(child) && IsWindowEnabled(child)!=enabled)
                EnableWindow(child,enabled);
        }

        internal void Hide()
        {
            if (shown && Owns(child)) ShowWindow(child,0);
            shown=false;
        }

        internal void Update(BrowserPanel browser)
        {
            if (child==0 || revision==browser.Frame.Revision) return;
            revision=browser.Frame.Revision;
            if (browser.Testing!=Id || browser.Sheet!=null || browser.Running) { Hide(); return; }
            var box=browser.Frame.Nodes.FirstOrDefault(n=>n.Key=="testing-surface").Visible;
            if (box.IsEmpty || !Owns(child)) { Hide(); return; }
            int x=(int)Math.Round(box.X),y=(int)Math.Round(box.Y);
            int w=(int)Math.Round(box.Width),h=(int)Math.Round(box.Height);
            // Child windows normally obscure retained menus. Subtract every
            // overlaid row from their native hit and presentation region.
            var region=CreateRectRgn(0,0,w,h);
            if (region==0) throw new Win32Exception();
            try
            {
                foreach (var node in browser.Frame.Nodes)
                {
                    if (node.Key!="tip" && !node.Key.StartsWith("menu/",StringComparison.Ordinal)) continue;
                    var r=node.Visible;
                    var hole=CreateRectRgn((int)Math.Floor(r.X)-x,(int)Math.Floor(r.Y)-y,
                        (int)Math.Ceiling(r.X+r.Width)-x,(int)Math.Ceiling(r.Y+r.Height)-y);
                    if (hole==0) throw new Win32Exception();
                    try { if (CombineRgn(region,region,hole,4)==0) throw new Win32Exception(); }
                    finally { DeleteObject(hole); }
                }
                if (SetWindowRgn(child,region,true)==0) throw new Win32Exception();
                region=0; // USER32 owns the region from here on.
            }
            finally { if (region!=0) DeleteObject(region); }
            if (!SetWindowPos(child,0,x,y,w,h,0x10|0x20|0x40)) throw new Win32Exception();
            shown=Accepted=true;
        }

        [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint hwnd,out uint pid);
        [DllImport("user32",SetLastError=true)] private static extern nint SetWindowLongPtrW(nint hwnd,int index,nint style);
        [DllImport("user32",SetLastError=true)] private static extern nint SetParent(nint hwnd,nint parent);
        [DllImport("user32")] private static extern nint GetParent(nint hwnd);
        [DllImport("user32")] private static extern bool EnableWindow(nint hwnd,bool enabled);
        [DllImport("user32")] private static extern bool IsWindowEnabled(nint hwnd);
        [DllImport("user32")] private static extern bool ShowWindow(nint hwnd,int command);
        [DllImport("user32",SetLastError=true)] private static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int w,int h,uint flags);
        [DllImport("user32",SetLastError=true)] private static extern int SetWindowRgn(nint hwnd,nint region,bool repaint);
        [DllImport("gdi32")] private static extern nint CreateRectRgn(int x,int y,int right,int bottom);
        [DllImport("gdi32")] private static extern int CombineRgn(nint target,nint first,nint second,int mode);
        [DllImport("gdi32")] private static extern bool DeleteObject(nint handle);
    }
}
