// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Kne.GraphicsPrototype.WindowProbe;

// Diagnostic probes only. Snapshot our own handle table, without names,
// stack traces or inspecting/closing any handle owned by the driver.
internal static partial class HandleSample
{
    // ProcessSnapshot.h PSS_HANDLE_ENTRY starts with HANDLE, Flags, ObjectType.
    // PssWalkSnapshot checks the exact size. Thread is the largest union member.
    [StructLayout(LayoutKind.Sequential)]
    private struct Entry
    {
        internal nint Handle;
        internal uint Flags, ObjectType;
        internal uint CapturedLow, CapturedHigh, Attributes, Access, Handles, Pointers, Paged, NonPaged, CreatedLow, CreatedHigh;
        internal ushort TypeLength;
        internal nint TypeName;
        internal ushort NameLength;
        internal nint Name;
        internal uint ExitStatus;
        internal nint Teb;
        internal uint Pid, Tid;
        internal nuint Affinity;
        internal int Priority, BasePriority;
        internal nint Start;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    private static partial uint PssCaptureSnapshot(nint process, uint flags, uint context, out nint snapshot);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    private static partial uint PssFreeSnapshot(nint process, nint snapshot);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    private static partial uint PssWalkMarkerCreate(nint allocator, out nint marker);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    private static partial uint PssWalkMarkerFree(nint marker);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll")]
    private static partial uint PssWalkSnapshot(nint snapshot, int kind, nint marker, out Entry entry, uint size);

    internal static string Read()
    {
        static void Check(uint code)
        {
            if (code != 0) throw new Win32Exception((int)code);
        }
        const int current = -1;
        const uint handlesAndTypes = 0x04 | 0x10 | 0x20;
        Span<int> counts = stackalloc int[7];
        counts.Clear();
        Check(PssCaptureSnapshot(current, handlesAndTypes, 0, out var snapshot));
        try
        {
            Check(PssWalkMarkerCreate(0, out var marker));
            try
            {
                while (true)
                {
                    uint code = PssWalkSnapshot(snapshot, 2, marker, out var entry, (uint)Marshal.SizeOf<Entry>());
                    if (code == 259) break; // ERROR_NO_MORE_ITEMS
                    Check(code);
                    counts[entry.ObjectType < counts.Length ? (int)entry.ObjectType : 0]++;
                }
            }
            finally { Check(PssWalkMarkerFree(marker)); }
        }
        finally { Check(PssFreeSnapshot(current, snapshot)); }
        return $" unknown={counts[0]} process={counts[1]} thread={counts[2]} mutex={counts[3]}" +
            $" event={counts[4]} section={counts[5]} semaphore={counts[6]}";
    }
}
