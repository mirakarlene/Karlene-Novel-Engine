// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Kne.GraphicsPrototype.WindowProbe;

// Diagnostic snapshots only. Keep neither a DXGI factory nor references
// to adapters between samples, especially across a Vulkan device teardown.
internal static unsafe partial class AdapterMemory
{
    [LibraryImport("dxgi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CreateDXGIFactory1(in Guid iid, out nint factory);

    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterDesc
    {
        public fixed char Name[128];
        public uint Vendor, Device, Subsystem, Revision;
        public nuint DedicatedVideo, DedicatedSystem, SharedSystem;
        public uint Low, High, Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OutputDesc
    {
        public fixed char Name[32];
        public int Left, Top, Right, Bottom, Attached, Rotation;
        public nint Monitor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryInfo { public ulong Budget, Usage, Available, Reservation; }

    private static nint* Table(nint value) => *(nint**)value;

    // IDXGIFactory1::EnumAdapters1 (12) and IDXGIAdapter::EnumOutputs (7)
    // have the same ABI. A successful call transfers one reference.
    private static bool Next(nint owner, int slot, uint i, out nint item)
    {
        nint value = 0;
        var enumerate = (delegate* unmanaged[Stdcall]<nint,uint,nint*,int>)Table(owner)[slot];
        int hr = enumerate(owner, i, &value);
        item = value;
        if (hr == unchecked((int)0x887A0002)) return false; // DXGI_ERROR_NOT_FOUND
        Marshal.ThrowExceptionForHR(hr);
        return true;
    }

    private static int AttachedOutputs(nint adapter)
    {
        int count = 0;
        for (uint i = 0; Next(adapter, 7, i, out var output); i++)
        {
            try
            {
                OutputDesc desc;
                var describe = (delegate* unmanaged[Stdcall]<nint,OutputDesc*,int>)Table(output)[7];
                Marshal.ThrowExceptionForHR(describe(output, &desc));
                if (desc.Attached != 0) count++;
            }
            finally { Marshal.Release(output); }
        }
        return count;
    }

    private static ulong? Usage(nint adapter, uint segment)
    {
        // IDXGIAdapter3::QueryVideoMemoryInfo, node 0. Keep unsupported
        // segments null. UMA does not imply a separate non-local budget.
        MemoryInfo info;
        var query = (delegate* unmanaged[Stdcall]<nint,uint,uint,MemoryInfo*,int>)Table(adapter)[14];
        return query(adapter, 0, segment, &info) < 0 ? null : info.Usage;
    }

    private static Dictionary<string,long> Counters(string counter, bool process)
    {
        var result = new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
        string prefix = process ? $"pid_{Environment.ProcessId}_" : "";
        string group = process ? "GPU Process Memory" : "GPU Adapter Memory";
        GpuMemory.ReadInstances($@"\{group}(*)\{counter}", (instance, value) =>
        {
            if (instance.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
                result.Add(instance[prefix.Length..],value);
        });
        return result;
    }

    internal static void AfterClose(string folder, int cycles, int chains)
    {
        // Both SDL and the retained device have ended. Give the driver
        // time for deferred releases without forcing a managed collection.
        Record(folder,"disposed",cycles,chains);
        Thread.Sleep(1000);
        Record(folder,"idle1",cycles,chains);
        Thread.Sleep(4000);
        Record(folder,"idle5",cycles,chains);
    }

    internal static void Record(string folder, string phase, int cycle, int chains)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess) throw new PlatformNotSupportedException();
        var shared = Counters("Shared Usage", true);
        var dedicated = Counters("Dedicated Usage", true);
        var committed = Counters("Total Committed", true);
        var system = Counters("Shared Usage", false);
        var rows = new List<object>();
        using var host = Process.GetCurrentProcess();
        var factoryId = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        var adapterId = new Guid("645967a4-1392-4310-a798-8053ce3e93fd");
        Marshal.ThrowExceptionForHR(CreateDXGIFactory1(in factoryId, out var factory));
        try
        {
            for (uint i = 0; Next(factory,12,i,out var adapter); i++)
            {
                try
                {
                    AdapterDesc desc;
                    var describe = (delegate* unmanaged[Stdcall]<nint,AdapterDesc*,int>)Table(adapter)[10];
                    Marshal.ThrowExceptionForHR(describe(adapter, &desc)); // IDXGIAdapter1::GetDesc1
                    if ((desc.Flags & 2) != 0) continue; // DXGI_ADAPTER_FLAG_SOFTWARE
                    // DXGI and Vulkan enumeration orders may differ. Join on
                    // the physical node's LUID rather than the ordinal.
                    string key = $"luid_0x{desc.High:x8}_0x{desc.Low:x8}_phys_0";
                    long? Find(Dictionary<string,long> values) => values.TryGetValue(key,out var v) ? v : null;
                    Marshal.ThrowExceptionForHR(Marshal.QueryInterface(adapter, in adapterId, out var v3));
                    try
                    {
                        rows.Add(new {
                            adapter = new string(desc.Name), outputs = AttachedOutputs(adapter), key,
                            shared = Find(shared), dedicated = Find(dedicated), committed = Find(committed),
                            adapterShared = Find(system), local = Usage(v3,0), nonlocal = Usage(v3,1)
                        });
                    }
                    finally { Marshal.Release(v3); }
                }
                finally { Marshal.Release(adapter); }
            }
        }
        finally { Marshal.Release(factory); }
        var sample = new { phase, cycle, chains, ws = host.WorkingSet64, priv = host.PrivateMemorySize64,
            at = Stopwatch.GetTimestamp(), frequency = Stopwatch.Frequency, rows };
        File.AppendAllText(Path.Combine(folder,"adapters.jsonl"), JsonSerializer.Serialize(sample) + "\n");
    }
}
