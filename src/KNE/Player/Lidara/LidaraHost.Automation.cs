// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Runtime.InteropServices;
using Lidara.UI.Core;
using Lidara.UI.Platform.Windows;

namespace KNE;

internal sealed partial class LidaraHost
{
    private WindowsBridge? automation;
    private UiRoot? document;
    private (long Generation, long Version, long Page, bool Modal) published;
    private Subclass? hook;
    private nint hooked;

    // SDL remains the sole source of native input. Only WM_GETOBJECT is
    // intercepted. Queued provider operations belong to the presented turn,
    // never to a later page that happens to reuse the same numeric node ids.
    private void PublishAutomation()
    {
        var root = page == null ? dialogue.AutomationRoot : menu.AutomationRoot;
        if (root == null || Window.Presented is not { } frame) return;
        var key = (generation, version, pageRevision, page != null);
        if (key != published || document != root)
        {
            automation?.Dispose();
            published = key;
            document = root;
            hook ??= HandleMessage;
            if (hooked == 0)
            {
                if (!SetWindowSubclass(Window.NativeHandle, hook, 1, 0))
                    throw new InvalidOperationException("Не удалось подключить UI Automation.");
                hooked = Window.NativeHandle;
            }
            automation = new(hooked, root, apply => dispatcher.BeginInvoke(new Action(() =>
            {
                if (closing || key != published || busy && prompt == null || !surface.CanInteract) return;
                try { if (!Expire()) apply(); }
                catch (Exception ex) { Fail(ex); }
            })), () =>
            {
                if (page != null) PageAction(menu.TakeAutomationAction());
                else if (dialogue.TakeAutomationAction() is { } command) Dispatch(command);
                else if (footer != null) HandleFooter();
                else Paint(force: true);
            });
        }
        var p = frame.Projection;
        automation!.PublishAutomation(p.Left, p.Top, p.ScaleX, p.ScaleY);
    }

    private void DetachAutomation()
    {
        if (hooked != 0) RemoveWindowSubclass(hooked, hook!, 1);
        hooked = 0;
        document = null;
        automation?.Dispose();
        automation = null;
    }

    private delegate nint Subclass(nint hwnd, uint message, nint w, nint l, nuint id, nuint data);
    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(nint hwnd, Subclass proc, nuint id, nuint data);
    [DllImport("comctl32.dll")]
    private static extern bool RemoveWindowSubclass(nint hwnd, Subclass proc, nuint id);
    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint hwnd, uint message, nint w, nint l);

    private nint HandleMessage(nint hwnd, uint message, nint w, nint l, nuint id, nuint data)
    {
        try
        {
            if (message == 0x3D && automation != null && automation.Handle((int)message, w, l, out var result))
                return result;
            if (message == 0x03 && Window.Presented != null && automation != null) PublishAutomation(); // WM_MOVE
            if (message == 0x82) DetachAutomation(); // WM_NCDESTROY
        }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex); }
        return DefSubclassProc(hwnd, message, w, l);
    }
}
