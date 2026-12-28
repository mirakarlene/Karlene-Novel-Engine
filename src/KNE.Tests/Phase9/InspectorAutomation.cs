// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Runtime.InteropServices;
using Lidara.UI.Platform.Windows;

namespace KNE.Tests.Phase9;

// SDL owns text and pointer input. Forward only WM_GETOBJECT so the same
// keystroke cannot be delivered again via the Win32 bridge.
internal sealed class InspectorAutomation : IDisposable
{
    private readonly nint hwnd;
    private readonly Subclass hook;
    private readonly Func<bool> current;
    private readonly WindowsBridge bridge;
    private bool disposed;

    internal InspectorAutomation(nint hwnd,InspectorBinding binding,Action refresh)
        : this(hwnd,binding.Panel.Root,() => binding.Current,refresh) { }

    internal InspectorAutomation(nint hwnd,Lidara.UI.Core.UiRoot root,Func<bool> current,Action refresh)
    {
        this.hwnd = hwnd;
        this.current = current;
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        bridge = new(hwnd,root,apply => dispatcher.BeginInvoke(new Action(() =>
        {
            // The provider validates its element ID. Also reject the gap
            // between replacing a document and presenting its first frame.
            if (!disposed && current()) apply();
        })),refresh);
        hook = Message;
        if (!SetWindowSubclass(hwnd,hook,1,0))
        {
            bridge.Dispose();
            throw new InvalidOperationException("Не удалось подключить UI Automation.");
        }
    }

    internal WindowsBridge Clipboard => bridge;
    internal void Publish()
    {
        if (!disposed && current()) bridge.PublishAutomation(0,0,1,1);
    }

    private delegate nint Subclass(nint hwnd,uint message,nint w,nint l,nuint id,nuint data);
    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(nint hwnd,Subclass proc,nuint id,nuint data);
    [DllImport("comctl32.dll")]
    private static extern bool RemoveWindowSubclass(nint hwnd,Subclass proc,nuint id);
    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint hwnd,uint message,nint w,nint l);

    private nint Message(nint handle,uint message,nint w,nint l,nuint id,nuint data)
    {
        try
        {
            if (message == 0x3D && current() && bridge.Handle((int)message,w,l,out var result)) return result;
            if (message == 3) Publish();
        }
        catch (Exception ex) { System.Diagnostics.Trace.TraceError(ex.ToString()); }
        return DefSubclassProc(handle,message,w,l);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        RemoveWindowSubclass(hwnd,hook,1);
        bridge.Dispose();
    }
}
#endif
