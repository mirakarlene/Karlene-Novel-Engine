// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.ComponentModel;
using System.Runtime.InteropServices;

namespace KNE;

// The standalone owner has no Dispatcher. SDL's event watch is notified by
// Win32 message dispatch, while IPC and frame deadlines post from other threads.
internal sealed partial class VideoLoop : SynchronizationContext
{
    private readonly Queue<(SendOrPostCallback Run, object? State)> pending = new();
    private readonly AutoResetEvent ready = new(false);
    private bool closed;

    private VideoLoop() { }

    internal static void Run(Func<CancellationToken, Task> start)
    {
        if (!OperatingSystem.IsWindows() || Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            throw new InvalidOperationException("The Windows video loop requires an STA thread.");
        if (Current != null) throw new InvalidOperationException("A video loop must own its thread.");
        using var stop = new CancellationTokenSource();
        var loop = new VideoLoop();
        SetSynchronizationContext(loop);
        try
        {
            var lifetime = start(stop.Token);
            // The final operation can finish off-thread without posting a
            // continuation here. Wake the owner even for that kind of task.
            if (!lifetime.IsCompleted)
                lifetime.ConfigureAwait(false).GetAwaiter().UnsafeOnCompleted(loop.Signal);
            loop.Pump(lifetime, stop);
            lifetime.GetAwaiter().GetResult();
        }
        finally
        {
            SetSynchronizationContext(null);
            lock (loop.pending)
            {
                loop.closed = true;
                loop.pending.Clear();
                loop.ready.Dispose();
            }
        }
    }

    private void Signal()
    {
        lock (pending)
            if (!closed) ready.Set();
    }

    public override SynchronizationContext CreateCopy() => this;

    public override void Send(SendOrPostCallback callback, object? state)
    {
        if (Current != this) throw new NotSupportedException("Post to the video thread asynchronously.");
        callback(state);
    }

    public override void Post(SendOrPostCallback callback, object? state)
    {
        lock (pending)
        {
            // A timer callback may already be running when the session ends.
            if (closed) return;
            pending.Enqueue((callback, state));
            if (pending.Count == 1) ready.Set();
        }
    }

    private void Pump(Task lifetime, CancellationTokenSource stop)
    {
        const uint allInput = 0x04ff, inputAvailable = 4, remove = 1, quit = 0x12;
        // Only Run's finally can close this handle, after the last wait.
        var signal = ready.SafeWaitHandle.DangerousGetHandle();
        while (!lifetime.IsCompleted)
        {
            // Limit both batches. Reposting callbacks must not starve window
            // messages and a busy mouse must not starve a completed IPC read.
            for (int i = 0; i < 64 && !lifetime.IsCompleted && PeekMessageW(out var msg, 0, 0, 0, remove) != 0; i++)
            {
                if (msg.Id == quit) { stop.Cancel(); continue; }
                TranslateMessage(in msg);
                DispatchMessageW(in msg);
            }
            for (int i = 0; i < 64 && !lifetime.IsCompleted; i++)
            {
                (SendOrPostCallback Run, object? State) work;
                lock (pending)
                    if (!pending.TryDequeue(out work)) break;
                work.Run(work.State);
            }
            if (lifetime.IsCompleted) break;
            lock (pending)
                if (pending.Count != 0) continue;
            // INPUTAVAILABLE includes messages inspected but left queued by SDL.
            if (MsgWaitForMultipleObjectsEx(1, in signal, uint.MaxValue, allInput, inputAvailable) == uint.MaxValue)
                throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Id;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public int X, Y;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint MsgWaitForMultipleObjectsEx(uint count, in nint handle, uint timeout, uint mask, uint flags);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int PeekMessageW(out Message message, nint hwnd, uint first, uint last, uint flags);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int TranslateMessage(in Message message);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint DispatchMessageW(in Message message);
}
