// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;

namespace KNE.Tests.Phase8;

// Optional read-only probe for the primary display on a single-screen rig.
// Use NVIDIA's public nvapi_interface.h IDs and NV_GET_VRR_INFO_V1 layout.
// An unavailable API is unknown, never evidence of fixed refresh.
internal sealed class DisplayProbe : IDisposable
{
    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint Query(uint id);

    [StructLayout(LayoutKind.Sequential, Size = 24)]
    private struct Info
    {
        public uint Version;
        public uint Flags;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Lifecycle();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Primary(out uint display);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Read(uint display, ref Info info);

    private readonly Lifecycle? unload;
    private readonly Read? read;
    private readonly uint display;

    private static T? Get<T>(uint id) where T : Delegate
    {
        var address = Query(id);
        return address == 0 ? null : Marshal.GetDelegateForFunctionPointer<T>(address);
    }

    internal DisplayProbe()
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess) return;
        try
        {
            var release = Get<Lifecycle>(0xd22bdd7e);
            if (release == null || Get<Lifecycle>(0x0150e828)?.Invoke() != 0) return;
            unload = release;
            if (Get<Primary>(0x1e9d8a31)?.Invoke(out display) == 0)
                read = Get<Read>(0xdf8fda57);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { }
    }

    internal string Status()
    {
        var info = new Info { Version = 0x10018 };
        return read?.Invoke(display, ref info) == 0 ? (info.Flags & 31).ToString() : "unknown";
    }

    public void Dispose() => unload?.Invoke();
}
