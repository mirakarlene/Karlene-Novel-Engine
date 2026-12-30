// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Kne.EditorRecovery;

// Windows SDK dwmapi.h, DWM_TIMING_INFO (pack 1). The compositor samples
// are desktop-wide. Only the matching ETW event proves this frame was shown.
[StructLayout(LayoutKind.Explicit, Size=292, Pack=1)]
internal struct MotionClock
{
    [FieldOffset(0)] private uint size;
    [FieldOffset(12)] internal long Period;
    [FieldOffset(28)] internal long Blank;
    [FieldOffset(36)] internal long Refresh;
    [FieldOffset(48)] internal long Compose;
    [FieldOffset(56)] internal long Frame;

    [DllImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DwmGetCompositionTimingInfo(nint window,ref MotionClock timing);

    internal static MotionClock Read()
    {
        MotionClock timing=new(){size=292};
        Marshal.ThrowExceptionForHR(DwmGetCompositionTimingInfo(0,ref timing));
        if(timing.Period<=0 || timing.Blank<=0) throw new InvalidDataException("Missing DWM timing");
        return timing;
    }
}

// Probe-only alternative to the editor limiter. Accept just the measured
// 60-on-120 case: never round an arbitrary monitor to two scans per frame.
internal sealed class MotionDeadline(int percent)
{
    internal long Next { get; private set; }

    internal void Advance(MotionClock sample,long started,int rate)
    {
        long period=sample.Period;
        long nominal=Stopwatch.Frequency/60;
        if(rate!=60 || Math.Abs(2*period-nominal)>nominal/200 ||
            Math.Abs(sample.Blank-started)>Stopwatch.Frequency/2)
            throw new InvalidDataException("Expected a current 120 Hz DWM clock");

        // Match EditorFrameClock's backlog policy. Find the nearest phase
        // even if the compositor reported an upcoming rather than past scan.
        // Limit corrections after the initial lock to 50 us per frame.
        bool reset=Next==0 || started-Next>nominal/4;
        long target=(reset?started:Next)+nominal;
        long shift=(sample.Blank+period*percent/100-target)%period;
        if(shift>period/2) shift-=period;
        if(shift< -period/2) shift+=period;
        long limit=Stopwatch.Frequency/20000;
        Next=target+(reset?shift:Math.Clamp(shift,-limit,limit));
    }
}

// Short wait experiment only. No spin loop, global timer resolution change
// or periodic callback. A failed high-resolution timer invalidates the run.
internal sealed class MotionTimer : WaitHandle
{
    [DllImport("kernel32.dll", EntryPoint="CreateWaitableTimerExW", SetLastError=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern Microsoft.Win32.SafeHandles.SafeWaitHandle Create(nint attributes,nint name,uint flags,uint access);

    [DllImport("kernel32.dll", EntryPoint="SetWaitableTimer", SetLastError=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int Arm(Microsoft.Win32.SafeHandles.SafeWaitHandle timer,in long due,int repeat,nint callback,nint state,int resume);

    internal MotionTimer()
    {
        SafeWaitHandle=Create(0,0,2,0x100002); // HIGH_RESOLUTION, SYNCHRONIZE | TIMER_MODIFY_STATE
        if(SafeWaitHandle.IsInvalid) throw new System.ComponentModel.Win32Exception();
    }

    internal void WaitUntil(long deadline)
    {
        while(true)
        {
            long remaining=deadline-Stopwatch.GetTimestamp();
            if(remaining<=0) return;
            long due=-Math.Max(1,remaining*TimeSpan.TicksPerSecond/Stopwatch.Frequency);
            if(Arm(SafeWaitHandle,in due,0,0,0,0)==0) throw new System.ComponentModel.Win32Exception();
            if(!WaitOne(1000)) throw new TimeoutException("Frame timer");
        }
    }
}
