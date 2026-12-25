// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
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
        try
        {
            wait = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) =>
                dispatcher.InvokeAsync(Notify, DispatcherPriority.Background), null, Timeout.Infinite, false);
        }
        catch { signal.Dispose(); throw; }
    }

    internal bool Arm(TimeSpan delay)
    {
        long ticks = Math.Max(1, delay.Ticks);
        deadline = Stopwatch.GetElapsedTime(0).Ticks + ticks;
        // A negative due time is relative, in 100 ns units. Never schedule
        // a periodic timer that could keep drawing while the scene is idle.
        if (SetWaitableTimer(signal.SafeWaitHandle, -ticks, 0, 0, 0, 0) != 0) return true;
        Cancel();
        return false;
    }

    private void Notify()
    {
        // A wake can already be in the dispatcher queue at cancel, rearm
        // or close. It cannot consume a later deadline or repaint twice.
        if (deadline == 0) return;
        var left = deadline - Stopwatch.GetElapsedTime(0).Ticks;
        if (left > 0 && SetWaitableTimer(signal.SafeWaitHandle, -left, 0, 0, 0, 0) != 0) return;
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
