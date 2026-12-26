// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;

// English PDH counter names also work on localized Windows installations.
// Multiple LUIDs can belong to one process. A missing instance is not zero usage.
internal static class GpuMemory
{
    [DllImport("pdh.dll")] static extern uint PdhOpenQueryW(nint data, nuint user, out nint query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(nint query, string name, nuint user, out nint counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(nint query);
    [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint bytes, out uint count, nint data);
    [StructLayout(LayoutKind.Sequential)]
    struct Item { public nint Name; public uint Status; public long Value; }

    internal static Dictionary<int, long> Read(string kind) =>
        ByProcess(@"\GPU Process Memory(*)\" + kind + " Usage");

    // Running Time is cumulative in 100 ns units. Concurrent engines can overlap.
    internal static Dictionary<int, long> EngineTicks() => ByProcess(@"\GPU Engine(*)\Running Time");

    static Dictionary<int, long> ByProcess(string path)
    {
        var result = new Dictionary<int, long>();
        ReadInstances(path, (instance,value) =>
        {
            if (instance.Split('_') is ["pid", var number, ..] && int.TryParse(number, out int pid))
                result[pid] = result.GetValueOrDefault(pid) + value;
        });
        return result;
    }

    // Keep the full PDH instance name for multi-adapter investigations.
    // A counter unavailable for this process must remain absent.
    internal static void ReadInstances(string path, Action<string,long> accept)
    {
        if (PdhOpenQueryW(0, 0, out var query) != 0) return;
        try
        {
            if (PdhAddEnglishCounterW(query, path, 0, out var counter) != 0 ||
                PdhCollectQueryData(query) != 0) return;
            uint bytes = 0;
            const uint large = 0x400;
            PdhGetFormattedCounterArrayW(counter, large, ref bytes, out _, 0);
            if (bytes == 0) return;
            nint data = Marshal.AllocHGlobal(checked((int)bytes));
            try
            {
                if (PdhGetFormattedCounterArrayW(counter, large, ref bytes, out var count, data) != 0) return;
                for (int i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<Item>(data + i * Marshal.SizeOf<Item>());
                    if (item.Status <= 1 && Marshal.PtrToStringUni(item.Name) is { } name)
                        accept(name, item.Value);
                }
            }
            finally { Marshal.FreeHGlobal(data); }
        }
        finally { PdhCloseQuery(query); }
    }
}
