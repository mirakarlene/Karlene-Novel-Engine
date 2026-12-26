// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;

namespace KNE;

// One auto-reset timer per animated window. The wait thread only queues
// a notification. All deadline changes and callbacks belong to the STA.
internal sealed partial class FrameTimer : IDisposable
{
    [LibraryImport("kernel32.dll", EntryPoint = "CreateWaitableTimerExW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeWaitHandle Create(nint attributes, nint name, uint flags, uint access);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int SetWaitableTimer(SafeWaitHandle timer, in long due, int period,
        nint completion, nint state, int resume);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CancelWaitableTimer(SafeWaitHandle timer);

    private sealed class Signal : WaitHandle
    {
        internal Signal(SafeWaitHandle handle) => SafeWaitHandle = handle;
    }

    private readonly Signal signal;
    private readonly RegisteredWaitHandle wait;
    private readonly Action repaint;
    private long deadline;
    private long armed;
    // The control run samples cumulative pauses once on the STA, without
    // EventSource payloads or per-wake closures. Only a test startup hook
    // can supply this in-process delegate. It never schedules a repaint.
    private readonly Action<long>? sample = AppContext.GetData("KNE.SampleWake") as Action<long>;

    [EventSource(Name = "KNE-Player-Timer")]
    private sealed class WakeEvents : EventSource
    {
        internal static readonly WakeEvents Log = new();

        [Event(1, Level = EventLevel.Verbose)]
        public void Wake(long armedAt, long due, long callback, long dispatched, long pause, int gen0, int gen1, int gen2)
            => WriteEvent(1, armedAt, due, callback, dispatched, pause, gen0, gen1, gen2);
    }

    internal static FrameTimer? TryCreate(Action repaint)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17134)) return null;
        const uint highResolution = 2, access = 0x00100002; // SYNCHRONIZE | TIMER_MODIFY_STATE
        var handle = Create(0, 0, highResolution, access);
        if (!handle.IsInvalid) return new(handle, repaint);
        handle.Dispose();
        return null;
    }

    private FrameTimer(SafeWaitHandle handle, Action repaint)
    {
        this.repaint = repaint;
        signal = new(handle);
        var dispatcher = Dispatcher.CurrentDispatcher;
        // Reuse the same action for each notification. Priority and
        // cancellation checks stay with the dispatcher on the owning STA.
        Action notify = Notify;
        try
        {
            wait = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) =>
            {
                if (WakeEvents.Log.IsEnabled()) QueueObserved(dispatcher);
                else dispatcher.InvokeAsync(notify, DispatcherPriority.Background);
            }, null, Timeout.Infinite, false);
        }
        catch { signal.Dispose(); throw; }
    }

    internal bool Arm(TimeSpan delay)
    {
        long ticks = Math.Max(1, delay.Ticks);
        armed = Stopwatch.GetElapsedTime(0).Ticks;
        deadline = armed + ticks;
        // A negative due time is relative, in 100 ns units. Never schedule
        // a periodic timer that could keep drawing while the scene is idle.
        if (SetWaitableTimer(signal.SafeWaitHandle, -ticks, 0, 0, 0, 0) != 0) return true;
        Cancel();
        return false;
    }

    // Keep the captured timestamp with its own dispatcher operation. A
    // later timer signal must never overwrite a queued callback's time.
    private void QueueObserved(Dispatcher dispatcher)
    {
        long callback = Stopwatch.GetElapsedTime(0).Ticks;
        dispatcher.InvokeAsync(() => Notify(callback), DispatcherPriority.Background);
    }

    private void Notify() => Notify(0);

    private void Notify(long callback)
    {
        // A wake can already be in the dispatcher queue at cancel, rearm
        // or close. It cannot consume a later deadline or repaint twice.
        if (deadline == 0) return;
        long dispatched = Stopwatch.GetElapsedTime(0).Ticks;
        var left = deadline - dispatched;
        if (left > 0 && SetWaitableTimer(signal.SafeWaitHandle, -left, 0, 0, 0, 0) != 0) return;
        // All timestamps and the cumulative CLR suspension time are in
        // 100 ns units. Only accepted notifications can cause a repaint.
        if (callback != 0)
            WakeEvents.Log.Wake(armed, deadline, callback, dispatched, GC.GetTotalPauseDuration().Ticks,
                GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
        sample?.Invoke(dispatched);
        deadline = 0;
        repaint();
    }

    internal void Cancel()
    {
        if (deadline == 0) return;
        deadline = 0;
        CancelWaitableTimer(signal.SafeWaitHandle);
    }

    public void Dispose()
    {
        Cancel();
        wait.Unregister(null);
        signal.Dispose();
    }
}
