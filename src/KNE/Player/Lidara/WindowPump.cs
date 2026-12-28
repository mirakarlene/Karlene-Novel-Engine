// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Windows.Threading;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using Lidara.UI.Core;

namespace KNE;

// The existing STA message loop dispatches Win32 messages for SDL too.
// Never run a second blocking SDL loop or wait synchronously for IPC here.
internal sealed class WindowPump : IDisposable
{
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private readonly Action<WindowInput> receive;
    private readonly Action<Exception> fail;
    private readonly WindowEvents events;
    private readonly DispatcherTimer timer;
    private readonly CompositorClock clock = new();
    private FrameTimer? precise;
    private bool triedPrecise;
    private readonly List<(WindowInput Input, ulong Time)> batch = new(64);
    private readonly Action<WindowInput, ulong> append;
    private int scheduled;
    private volatile bool closed;
    private bool blurred;
    private bool draining, deferred;

    internal static UiKey? ExtensionKey(WindowKey key) => key switch
    {
        WindowKey.PageUp => UiKey.PageUp,
        WindowKey.PageDown => UiKey.PageDown,
        _ => Key(key)
    };

    internal static UiKey? Key(WindowKey key) => key switch
    {
        WindowKey.Enter => UiKey.Enter, WindowKey.Space => UiKey.Space,
        WindowKey.Tab or WindowKey.Down or WindowKey.Up => UiKey.Tab,
        WindowKey.Escape => UiKey.Escape, WindowKey.Backspace => UiKey.Backspace,
        WindowKey.Delete => UiKey.Delete, WindowKey.Left => UiKey.Left, WindowKey.Right => UiKey.Right,
        WindowKey.Home => UiKey.Home, WindowKey.End => UiKey.End,
        _ => (UiKey?)null
    };

    private ulong inputSince;

    internal void BeginInputScope() => inputSince = WindowEvents.NowNs;

    internal WindowPump(SceneWindow window, Action<WindowInput> receive, Action<Exception> fail)
    {
        this.receive = receive;
        append = (input, time) => batch.Add((input, time));
        this.fail = fail;
        timer = new(DispatcherPriority.Background, dispatcher);
        timer.Tick += Tick;
        events = window.Observe(Wake);
        Wake();
    }

    private void Wake()
    {
        if (closed || Interlocked.Exchange(ref scheduled, 1) != 0) return;
        dispatcher.InvokeAsync(Drain, DispatcherPriority.Background);
    }

    private void Drain()
    {
        if (closed) return;
        Interlocked.Exchange(ref scheduled, 0);
        // A synchronous Win32 resize can dispatch another pending wake while
        // SDL is pumping. A nested drain must never reuse the outer batch.
        if (draining) { deferred = true; return; }
        draining = true;
        try
        {
            batch.Clear();
            if (events.DrainTimed(append)) Wake();
            // The recipient may replace the window or close the whole display.
            // No native event pointer survives into that callback.
            foreach (var (input, time) in batch)
            {
                if (closed) return;
                // A previous callback in this same batch may have opened or
                // dismissed a modal. Never replay its remaining keys on the game.
                if (time < inputSince && input.Action is WindowAction.Key or WindowAction.Text or
                    WindowAction.Move or WindowAction.Press or WindowAction.Release or WindowAction.Wheel) continue;
                if (input.Action == WindowAction.Blur) blurred = true;
                if (input.Action == WindowAction.Focus) blurred = false;
                if (blurred && input.Action is WindowAction.Key or WindowAction.Text) continue;
                receive(input);
            }
        }
        catch (Exception error) { fail(error); }
        finally
        {
            draining = false;
            if (deferred) { deferred = false; Wake(); }
        }
    }

    internal void Arm(TimeSpan? animation, TimeSpan? timeout = null)
    {
        if (closed) return;
        timer.Stop();
        precise?.Cancel();
        var remaining = clock.Delay(animation, timeout);
        if (remaining == null) return;
        if (animation != null)
        {
            if (!triedPrecise)
            {
                triedPrecise = true;
                precise = FrameTimer.TryCreate(() => Tick(null, EventArgs.Empty));
            }
            if (precise?.Arm(remaining.Value) == true) return;
        }
        // Keep the original STA timer for non-animated scenes and systems
        // without high-resolution waitable timers.
        timer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, Math.Ceiling(remaining.Value.TotalMilliseconds)));
        timer.Start();
    }

    private void Tick(object? sender, EventArgs args)
    {
        timer.Stop();
        if (closed) return;
        try { receive(new(WindowAction.Repaint)); }
        catch (Exception error) { fail(error); }
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        timer.Stop();
        timer.Tick -= Tick;
        precise?.Dispose();
        events.Dispose();
    }
}
