// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using Lidara.UI.Core;

namespace KNE;

// The existing STA message loop dispatches Win32 messages for SDL too.
// Never run a second blocking SDL loop or wait synchronously for IPC here.
internal sealed class WindowPump : IDisposable
{
    private readonly SynchronizationContext owner;
    private readonly Action<WindowInput> receive;
    private readonly Action<Exception> fail;
    private readonly WindowEvents events;
    private readonly Timer timer;
    private long deadline;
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

    internal bool TriggerInput { set => events.TriggerInput = value; }
    internal bool PointerMotion { set => events.EditorInput = value; }

    private ulong inputSince;

    internal void BeginInputScope() => inputSince = WindowEvents.NowNs;

    internal WindowPump(SceneWindow window, Action<WindowInput> receive, Action<Exception> fail,
        SynchronizationContext? owner = null, bool playerInput = false)
    {
        this.owner = owner ?? SynchronizationContext.Current ?? throw new InvalidOperationException("Missing video thread context");
        this.receive = receive;
        append = (input, time) => batch.Add((input, time));
        this.fail = fail;
        timer = new Timer(_ => this.owner.Post(static state => ((WindowPump)state!).TimeoutTick(), this));
        events = window.Observe(Wake);
        events.PlayerInput = playerInput;
        Wake();
    }

    private void Wake()
    {
        if (closed || Interlocked.Exchange(ref scheduled, 1) != 0) return;
        owner.Post(static state => ((WindowPump)state!).Drain(), this);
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
                if (time < inputSince && input.Action is WindowAction.Key or WindowAction.Text or WindowAction.Composition or
                    WindowAction.Move or WindowAction.Press or WindowAction.Release or WindowAction.Wheel) continue;
                if (input.Action == WindowAction.Blur) blurred = true;
                if (input.Action == WindowAction.Focus) blurred = false;
                if (blurred && input.Action is WindowAction.Key or WindowAction.Text or WindowAction.Composition) continue;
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
        if (deadline != 0) timer.Change(Timeout.Infinite, Timeout.Infinite);
        deadline = 0;
        precise?.Cancel();
        var remaining = clock.Delay(animation, timeout);
        if (remaining == null) return;
        if (animation != null)
        {
            if (!triedPrecise)
            {
                triedPrecise = true;
                precise = FrameTimer.TryCreate(Tick, owner);
            }
            if (precise?.Arm(remaining.Value) == true) return;
        }
        deadline = Stopwatch.GetElapsedTime(0).Ticks + Math.Max(1, remaining.Value.Ticks);
        Schedule(remaining.Value);
    }

    private void Schedule(TimeSpan delay) =>
        timer.Change((int)Math.Clamp(Math.Ceiling(delay.TotalMilliseconds), 1, int.MaxValue), Timeout.Infinite);

    private void TimeoutTick()
    {
        // A callback already posted by the pool can outlive cancellation
        // or a switch to an animated frame. Only the STA owns this deadline.
        if (closed || deadline == 0) return;
        long left = deadline - Stopwatch.GetElapsedTime(0).Ticks;
        if (left > 0) { Schedule(TimeSpan.FromTicks(left)); return; }
        deadline = 0;
        Tick();
    }

    private void Tick()
    {
        if (closed) return;
        try { receive(new(WindowAction.Repaint)); }
        catch (Exception error) { fail(error); }
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        timer.Dispose();
        precise?.Dispose();
        events.Dispose();
    }
}
