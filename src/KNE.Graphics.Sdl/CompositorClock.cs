// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace KNE.Graphics.Sdl;

// One clock per display loop. The host retains control over the actual
// wait, without blocking the GPU queue on a separate DwmFlush.
public sealed partial class CompositorClock
{
    // Windows SDK dwmapi.h uses pack(1). The caller must pass the size of
    // the complete structure, including the counters after qpcVBlank.
    [StructLayout(LayoutKind.Explicit, Size = 292, Pack = 1)]
    private struct Timing
    {
        [FieldOffset(0)] internal uint Size;
        [FieldOffset(12)] internal long Period;
        [FieldOffset(28)] internal long Blank;
    }

    [LibraryImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int DwmGetCompositionTimingInfo(nint window, ref Timing info);

    private bool available = OperatingSystem.IsWindows();
    private readonly AnimationPacer pacer = new();
    private long nextSample;
    private DisplayCadence clock;
    internal int Samples { get; private set; }
    internal long Period => clock.Period;
    internal DisplayCadence Cadence => clock;
    // Only the diagnostic probe sweeps phases with a sample on each tick.
    internal int? DiagnosticPhase { get; init; }

    // Both delays refer to the same sample of the playback clock. Only
    // animation may wait for a scan. A choice timeout always wins a tie,
    // including when it falls between the raw and aligned deadlines.
    public TimeSpan? Delay(TimeSpan? animation, TimeSpan? timeout)
    {
        if (animation is not { } frame || timeout <= frame) return timeout;
        if (frame <= TimeSpan.Zero) return frame;
        long now = Stopwatch.GetElapsedTime(0).Ticks;
        var aligned = TimeSpan.FromTicks(Align(checked(now + frame.Ticks), now) - now);
        return timeout < aligned ? timeout : aligned;
    }

    internal long Align(long deadline, long now)
    {
        if (!available || deadline <= now) return deadline;
        if (now >= nextSample)
        {
            nextSample = now + (DiagnosticPhase == null ? TimeSpan.TicksPerSecond/4 : 0);
            Timing data = new() { Size = 292 };
            try
            {
                clock = default;
                if (DwmGetCompositionTimingInfo(0, ref data) == 0)
                {
                    static long Ticks(long qpc) => (long)(qpc * ((double)TimeSpan.TicksPerSecond / Stopwatch.Frequency));
                    clock = new(Ticks(data.Blank), Ticks(data.Period));
                    if (clock.IsCurrent(now)) Samples++;
                }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                available = false;
            }
        }
        if (DiagnosticPhase is not int phase || !clock.IsCurrent(now)) return pacer.Wake(clock, deadline, now);
        long mark = clock.Blank + clock.Period * (phase - 50) / 100;
        if (mark > now) mark -= clock.Period;
        return pacer.Wake(new(mark, clock.Period), deadline, now);
    }
}
