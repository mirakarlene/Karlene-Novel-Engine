// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Runtime.InteropServices;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Rendering;
using KNE.Graphics.Sdl;
using Lidara.UI.Core;
using Lidara.UI.Platform.Windows;

namespace KNE.Player.Native;

internal sealed partial class GameHost
{
    private WindowsBridge? bridge;
    private UiRoot? document;
    private readonly SynchronizationContext owner = SynchronizationContext.Current!;
    private Subclass? hook;
    private nint hwnd;
    private SceneWindow? observed;
    private bool typing, fullscreen, blurred, previewAccepted, previewOffered;
    private (int Width, int Height) minimum;
    private bool HasPage => InMenu || page != null || prompt != null || extensionView != null;

    private void Attach()
    {
        pump = new WindowPump(Window, Input, error => { failure = error; lifetime.Cancel(); }, playerInput: true);
        pump.PointerMotion = Embedded;
        pump.BeginInputScope();
        observed = Window;
        hwnd = Window.NativeHandle;
        hook = Message;
        if (!SetWindowSubclass(hwnd, hook, 1, 0)) throw new InvalidOperationException("Cannot install UIA hook");
        if (resize == 0) Window.CenterInWorkArea(project.Window.Width, ClientHeight);
        minimum = default;
        UpdateBounds();
        if (console != null && detached == null)
        {
            // Disposing the previous WindowsBridge suspends the retained
            // console tree. Resume its selected field with the new HWND.
            console.Root.Input.Activate(!blurred);
            BindConsole();
        }
    }

    private void RetireWindow(IFrameOutput retiring)
    {
        if (observed != retiring) return;
        // A rejected replacement may be disposed without ever receiving input.
        // Dispose the old pump before SDL destroys its window ID and HWND.
        observed = null;
        pump.Dispose();
        if (detached == null)
        {
            consoleBridge?.Dispose();
            consoleBridge = null;
        }
        Detach();
    }

    private void ShowOutput()
    {
        // The editor verifies the HWND against the child PID and attaches
        // the hidden surface before revealing it. Send replacements too.
        if (project.Draft?.InTab==true) Console.WriteLine("surface "+Window.NativeHandle);
        else if (project.Draft?.WaitForEditor!=true || previewAccepted) Window.Show();
        else previewOffered=true;
    }

    private void UpdateBounds()
    {
        var metrics = Window.Metrics();
        if (metrics.Width <= 0 || fullscreen || project.Draft?.InTab==true) return;
        // Re-evaluate the work area on display changes even at equal DPI.
        var available = Window.AvailableClientSize;
        var next = (Math.Min(available.Width, Projection.Physical(640, metrics.DpiX)),
            Math.Min(available.Height, Projection.Physical(480, metrics.DpiY)));
        if (next == minimum) return;
        minimum = next;
        Window.MinimumSize(minimum.Width, minimum.Height);
    }

    private void ToggleScreen()
    {
        if (project.Draft?.InTab==true) return;
        // SDL stores the last floating client bounds when entering borderless
        // fullscreen. Wait for the actual extent before reprojecting UIA/IME.
        if (verification != null) ControlRoute.CheckWindow(fullscreen);
        Window.Fullscreen(!fullscreen);
        Window.Sync();
        fullscreen = !fullscreen;
        UpdateBounds();
        if (verification != null) ControlRoute.CheckWindow(fullscreen);
        Paint();
    }

    private void ReleaseDocument()
    {
        if (typing) Window.TextInput(typing = false);
        document?.Input.CancelPress();
        document?.Input.Activate(true);
        if (document?.Input.Composing == true) document.Input.Compose(null);
        bridge?.Dispose();
        bridge = null;
        document = null;
        pressedButton = null;
        pressed = advance = false;
    }

    private void Detach()
    {
        if (hwnd != 0) RemoveWindowSubclass(hwnd, hook!, 1);
        hwnd = 0;
        ReleaseDocument();
    }

    private void PublishDocument()
    {
        // The end panel temporarily owns keyboard and UI Automation focus.
        // On rewind or restart reattach the document of the new frame.
        var end = panel?.ModalPage;
        var root = HasPage ? menu.AutomationRoot : end?.AutomationRoot ?? dialogue.AutomationRoot;
        if (root == null || Window.Presented is not { } frame) return;
        if (root != document)
        {
            ReleaseDocument();
            document = root;
            document.Input.Activate(!blurred);
            // WindowsBridge checks its own lifetime when the queued action
            // runs. Retire it on every turn, even when Lidara reuses a root.
            bridge = new(hwnd, root, apply => owner.Post(_ =>
            {
                if (!ready || frameLocked || lifetime.IsCancellationRequested || !surface.CanInteract) return;
                try { if (!Expire()) apply(); }
                catch (Exception ex) { failure = ex; lifetime.Cancel(); }
            }, null), () =>
            {
                pump.BeginInputScope();
                if (HasPage) PageAction(menu.TakeAutomationAction());
                else if (end?.TakeAutomationAction() is { } action) panel!.Invoke?.Invoke(action);
                else if (dialogue.TakeAutomationAction() is { } command) Send(command);
                if (footer != null) HandleFooter();
                if (ready) Paint();
            });
        }
        var p = frame.Projection;
        bridge!.PublishAutomation(p.Left, p.Top, p.ScaleX, p.ScaleY);
        bool edit = end == null && !blurred && (HasPage
            ? extensionView!=null
                ? menu.Frame.Nodes.Any(node=>node.Id==menu.Focus && node.Semantics.Role=="edit")
                : page=="saves" && menu.FocusedAction=="edit_slot"
            : dialogue.Editing);
        if (typing != edit) Window.TextInput(typing = edit);
        if (typing)
        {
            // An empty editor may not yet have a shaped caret. Keep SDL text
            // input active and position candidates at the field's leading edge.
            var caret = root.Input.Caret ?? root.LastPresented!.Value.Nodes.First(node => node.Id == (HasPage ? menu.Focus : dialogue.Focused)).Visible;
            Window.InputArea((int)Math.Round(p.Left + caret.X * p.ScaleX),
                (int)Math.Round(p.Top + caret.Y * p.ScaleY),
                1, (int)Math.Ceiling(caret.Height * p.ScaleY));
        }
    }

    private static UiKey? Key(WindowInput input) => input.Shortcut switch
    {
        'A' => UiKey.SelectAll, 'C' => UiKey.Copy, 'V' => UiKey.Paste,
        'X' => UiKey.Cut, 'Z' => UiKey.Undo, 'Y' => UiKey.Redo,
        _ => WindowPump.Key(input.Key)
    };

    // SDL is the sole source of keyboard, composition and pointer messages.
    // Forward only the automation request, never dispatch input twice.
    private nint Message(nint handle, uint message, nint w, nint l, nuint id, nuint data)
    {
        try
        {
            if (message == 0x3D && Embedded && consoleBridge != null && consoleBridge.Handle((int)message,w,l,out var consoleResult))
                return consoleResult;
            if (message == 0x3D && bridge != null && bridge.Handle((int)message, w, l, out var result)) return result;
            if (message == 3 && ready && bridge != null && Window.Presented is { } frame)
            {
                var p = frame.Projection;
                bridge.PublishAutomation(p.Left, p.Top, p.ScaleX, p.ScaleY);
            }
            if (message == 0x82) Detach();
        }
        catch (Exception ex) { failure = ex; lifetime.Cancel(); }
        return DefSubclassProc(handle, message, w, l);
    }

    private delegate nint Subclass(nint hwnd, uint message, nint w, nint l, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint hwnd, Subclass proc, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint hwnd, Subclass proc, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint hwnd, uint message, nint w, nint l);
}
