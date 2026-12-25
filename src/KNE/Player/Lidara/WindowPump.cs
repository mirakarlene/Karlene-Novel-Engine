// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Windows.Threading;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;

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
    private readonly List<WindowInput> batch = new(64);
    private int scheduled;
    private volatile bool closed;

    internal WindowPump(SceneWindow window, Action<WindowInput> receive, Action<Exception> fail)
    {
        this.receive = receive;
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
        try
        {
            batch.Clear();
            if (events.Drain(batch.Add)) Wake();
            // The recipient may replace the window or close the whole display.
            // No native event pointer survives into that callback.
            foreach (var input in batch)
            {
                if (closed) return;
                receive(input);
            }
        }
        catch (Exception error) { fail(error); }
    }

    internal void Arm(TimeSpan? remaining)
    {
        timer.Stop();
        if (closed || remaining == null) return;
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
        events.Dispose();
    }
}
