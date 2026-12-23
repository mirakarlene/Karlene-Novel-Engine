// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace KNE.Graphics.Sdl;

// One clock per display loop. SDL retains control over the actual wait, so
// neither Vulkan nor GL has to block the GPU queue on a separate DwmFlush.
internal sealed partial class CompositorClock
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

    internal long Align(long deadline, long now)
    {
        if (!available || deadline <= now) return deadline;
        if (now >= nextSample)
        {
            nextSample = now + TimeSpan.TicksPerSecond/4;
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
        return pacer.Wake(clock, deadline, now);
    }
}
