// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using Lidara.UI.Core;

namespace Lidara.UI.Platform.Windows;

/// <summary>One bridge per HWND, used on its STA thread. Forward messages before the default window procedure.</summary>
public sealed partial class WindowsBridge : IUiClipboard, IDisposable
{
    private readonly nint hwnd;
    private readonly UiRoot root;
    private readonly Action<Action> post;
    private readonly Action repaint;
    private readonly AutomationTree tree;
    private int wheelRemainder;
    private char high;
    private long imeOwner;
    private bool disposed;
    private bool automationOnly;

    /// <summary>Expose a projected document whose native input and capture belong to a separate host.</summary>
    public void PublishAutomation(double left, double top, double scaleX, double scaleY)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        automationOnly = true;
        Native.Point origin = default;
        Native.ClientToScreen(hwnd, ref origin);
        tree.Update(root.LastPresented, Input, origin.X + left, origin.Y + top, scaleX, scaleY);
    }

    /// <summary>The post callback must enqueue work on the host thread without waiting for it.</summary>
    public WindowsBridge(nint hwnd, UiRoot root, Action<Action> post, Action repaint)
    {
        if (hwnd == 0) throw new ArgumentException("Expected a live HWND.", nameof(hwnd));
        this.hwnd = hwnd;
        this.root = root ?? throw new ArgumentNullException(nameof(root));
        this.post = post ?? throw new ArgumentNullException(nameof(post));
        this.repaint = repaint ?? throw new ArgumentNullException(nameof(repaint));
        tree = new AutomationTree(hwnd, QueueAction);
    }

    private UiInput Input => root.Input;

    private void QueueAction(long id, string action, string? value)
    {
        if (Volatile.Read(ref disposed)) return;
        post(() =>
        {
            // Validate again after queuing. The originating field may have
            // disappeared or been replaced by a new document with the same keys.
            if (disposed || !Input.Allowed(id)) return;
            if (action == "focus") { Native.SetFocus(hwnd); Input.Focus(id); }
            else if (action == "invoke") Input.Invoke(id);
            else if (action == "scroll") Input.Scroll(id, int.Parse(value!, System.Globalization.CultureInfo.InvariantCulture));
            else if (action == "value") Input.SetValue(id, value!);
            repaint();
        });
    }

    /// <summary>Refresh automation and IME positions after presentation, resize, move or target loss.</summary>
    public void Publish()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (imeOwner != 0 && (!Input.Composing || imeOwner != Input.Focused)) CancelIme();
        Native.Point origin = default;
        Native.ClientToScreen(hwnd, ref origin);
        tree.Update(root.LastPresented, Input, origin.X, origin.Y);
        if (Input.Caret is { } caret) PositionIme(caret);
    }

    /// <summary>Returns true if the caller should skip DefWindowProc and use the supplied result.</summary>
    public bool Handle(int message, nint wParam, nint lParam, out nint result)
    {
        result = 0;
        if (disposed) return false;
        bool handled = true;
        switch (message)
        {
            case 0x003D: // WM_GETOBJECT: let the system handle legacy objects.
                if (unchecked((int)lParam) != -25) return false;
                result = System.Windows.Automation.Provider.AutomationInteropProvider
                    .ReturnRawElementProvider(hwnd, wParam, lParam, tree);
                return true;
            case 0x0007: Input.Activate(true); handled = false; break;
            case 0x0008:
                high = default;
                CancelIme();
                Input.Activate(false);
                if (Native.GetCapture() == hwnd) Native.ReleaseCapture();
                handled = false;
                break;
            case 0x020A: // WM_MOUSEWHEEL is in screen coordinates, unlike button messages.
                Native.Point origin = default;
                Native.ClientToScreen(hwnd, ref origin);
                wheelRemainder += (short)((long)wParam >> 16);
                int steps = wheelRemainder / 120;
                wheelRemainder %= 120;
                handled = Input.Wheel(X(lParam) - origin.X, Y(lParam) - origin.Y, -steps);
                break;
            case 0x0201: // WM_LBUTTONDOWN
                Native.SetFocus(hwnd);
                handled = Input.Press(X(lParam), Y(lParam), Down(0x10));
                if (handled) Native.SetCapture(hwnd);
                break;
            case 0x0200:
                if (Input.Captured == 0) return false;
                Input.Drag(X(lParam), Y(lParam));
                break;
            case 0x0202:
                if (Input.Captured == 0 && Native.GetCapture() != hwnd) return false;
                Input.Release(X(lParam), Y(lParam));
                if (Native.GetCapture() == hwnd) Native.ReleaseCapture();
                break;
            case 0x0215: // WM_CAPTURECHANGED
                Input.CancelPress();
                return false;
            case 0x0100:
                var key = Map((int)wParam, Down(0x11));
                if (key == null) return false;
                if (key == UiKey.Escape && imeOwner != 0) CancelIme();
                else handled = Input.Key(key.Value, Down(0x10), (lParam & (1 << 30)) != 0, this);
                break;
            case 0x0102: // WM_CHAR is UTF-16. A surrogate pair is a single edit.
                char c = (char)wParam;
                if (char.IsControl(c) || imeOwner != 0) return true;
                if (char.IsHighSurrogate(c)) { high = c; return true; }
                string? value = char.IsLowSurrogate(c) ? high == 0 ? null : new string([high, c]) : c.ToString();
                high = default;
                handled = value != null && Input.Text(value);
                break;
            case 0x010D: // WM_IME_STARTCOMPOSITION
                if (!Input.Compose("")) return false;
                imeOwner = Input.Focused;
                break;
            case 0x010F: // WM_IME_COMPOSITION
                if (imeOwner == 0 || !Input.Composing || imeOwner != Input.Focused) return true;
                var context = Native.ImmGetContext(hwnd);
                if (context == 0) return false;
                try
                {
                    if ((lParam & 0x800) != 0 && Composition(context, 0x800) is { } committed)
                    {
                        imeOwner = 0;
                        Input.Text(committed);
                    }
                    if ((lParam & 8) != 0 && Composition(context, 8) is { } preview && Input.Compose(preview))
                        imeOwner = Input.Focused;
                }
                finally { Native.ImmReleaseContext(hwnd, context); }
                break;
            case 0x010E:
                imeOwner = 0;
                if (Input.Composing) Input.Compose(null);
                break;
            default: return false;
        }
        repaint();
        return handled;
    }

    private static double X(nint p) => unchecked((short)(long)p);
    private static double Y(nint p) => unchecked((short)((long)p >> 16));
    private static bool Down(int key) => Native.GetKeyState(key) < 0;
    private static UiKey? Map(int code, bool control) => (code, control) switch
    {
        (9, _) => UiKey.Tab, (13, _) => UiKey.Enter, (32, _) => UiKey.Space, (27, _) => UiKey.Escape,
        (37, _) => UiKey.Left, (38, _) => UiKey.Up, (39, _) => UiKey.Right, (40, _) => UiKey.Down,
        (33, _) => UiKey.PageUp, (34, _) => UiKey.PageDown,
        (36, _) => UiKey.Home, (35, _) => UiKey.End, (8, _) => UiKey.Backspace, (46, _) => UiKey.Delete,
        (65, true) => UiKey.SelectAll, (67, true) => UiKey.Copy, (86, true) => UiKey.Paste,
        (88, true) => UiKey.Cut, (90, true) => UiKey.Undo, (89, true) => UiKey.Redo,
        _ => null
    };

    private static string? Composition(nint context, uint flag)
    {
        int bytes = Native.ImmGetCompositionStringW(context, flag, null, 0);
        if (bytes < 0 || bytes % 2 != 0) return null;
        var data = new byte[bytes];
        return Native.ImmGetCompositionStringW(context, flag, data, (uint)bytes) == bytes
            ? System.Text.Encoding.Unicode.GetString(data) : null;
    }

    private void CancelIme()
    {
        if (imeOwner == 0) return;
        imeOwner = 0;
        Input.Compose(null);
        nint context = Native.ImmGetContext(hwnd);
        if (context == 0) return;
        try { Native.ImmNotifyIME(context, 0x15, 4, 0); }
        finally { Native.ImmReleaseContext(hwnd, context); }
    }

    private void PositionIme(UiRect caret)
    {
        nint context = Native.ImmGetContext(hwnd);
        if (context == 0) return;
        try
        {
            // IMM expects physical client coordinates. The frame already
            // accounts for scrolling, viewport projection and DPI.
            var point = new Native.Point { X = (int)caret.X, Y = (int)Math.Ceiling(caret.Y + caret.Height) };
            var candidate = new Native.Candidate { Style = 0x40, Position = point };
            Native.ImmSetCandidateWindow(context, ref candidate);
            var composition = new Native.Composition { Style = 2, Position = point };
            Native.ImmSetCompositionWindow(context, ref composition);
        }
        finally { Native.ImmReleaseContext(hwnd, context); }
    }

    string? IUiClipboard.Read()
    {
        try { return System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : null; }
        catch (ExternalException) { return null; }
    }

    bool IUiClipboard.Write(string text)
    {
        try { System.Windows.Clipboard.SetText(text); return true; }
        catch (ExternalException) { return false; }
    }

    /// <summary>Disconnect providers and pending composition before the host destroys the HWND.</summary>
    public void Dispose()
    {
        if (disposed) return;
        Volatile.Write(ref disposed, true);
        tree.Close();
        if (automationOnly) return;
        CancelIme();
        Input.Activate(false);
        if (Native.GetCapture() == hwnd) Native.ReleaseCapture();
    }
}
