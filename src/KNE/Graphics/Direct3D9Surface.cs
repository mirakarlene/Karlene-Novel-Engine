// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace KNE;

// D3DImage consumes an IDirect3DSurface9. Keep the small D3D9Ex bridge here so
// the Windows player can still be exported with the .NET SDK alone.
internal sealed unsafe partial class Direct3D9SurfaceDevice : IDisposable
{
    private const uint SdkVersion = 32, Hal = 1;
    private const uint FpuPreserve = 0x2, Multithreaded = 0x4, HardwareVertexProcessing = 0x40;
    private const uint SwapEffectDiscard = 1, PresentImmediately = 0x80000000;
    private const uint RenderTarget = 1, A8R8G8B8 = 21, DefaultPool = 0;
    private readonly ComReference device;
    internal nint Monitor { get; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PresentParameters
    {
        internal uint Width, Height, Format, Count, Samples, SampleQuality, SwapEffect;
        internal nint Window;
        internal int Windowed, AutoDepthStencil;
        internal uint DepthStencilFormat, Flags, RefreshRate, PresentInterval;
    }

    [LibraryImport("d3d9.dll")]
    private static partial int Direct3DCreate9Ex(uint sdkVersion, out nint api);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint window, uint flags);

    // An off-screen window has no WPF compositor to consume the shared surface.
    internal static nint FindMonitor(nint window) => MonitorFromWindow(window, 0); // MONITOR_DEFAULTTONULL

    internal Direct3D9SurfaceDevice(nint window, nint monitor)
    {
        Monitor = monitor;
        Marshal.ThrowExceptionForHR(Direct3DCreate9Ex(SdkVersion, out nint nativeApi));
        using var api = new ComReference(nativeApi);
        nint* table = *(nint**)nativeApi;
        // Slots are the IDirect3D9Ex ABI from d3d9.h, including IUnknown.
        var getCount = (delegate* unmanaged[Stdcall]<nint, uint>)table[4];
        var getMonitor = (delegate* unmanaged[Stdcall]<nint, uint, nint>)table[15];
        uint count = getCount(nativeApi);
        uint index = 0;
        while (index < count && getMonitor(nativeApi, index) != monitor) index++;
        if (index == count) throw new NotSupportedException("No D3D9Ex adapter for the game window.");

        var createDevice = (delegate* unmanaged[Stdcall]<nint, uint, uint, nint, uint, PresentParameters*, nint, nint*, int>)table[20];
        var parameters = new PresentParameters
        {
            Width = 1, Height = 1, Window = window, Windowed = 1,
            SwapEffect = SwapEffectDiscard, PresentInterval = PresentImmediately
        };
        nint nativeDevice;
        // WPF can access the surface from its composition thread.
        Marshal.ThrowExceptionForHR(createDevice(nativeApi, index, Hal, window,
            FpuPreserve | Multithreaded | HardwareVertexProcessing, &parameters, 0, &nativeDevice));
        device = new ComReference(nativeDevice);
    }

    internal SharedSurface OpenSurface(nint sharedHandle, uint width, uint height)
    {
        nint nativeDevice = device.DangerousGetHandle();
        var createTexture = (delegate* unmanaged[Stdcall]<nint, uint, uint, uint, uint, uint, uint, nint*, nint*, int>)
            (*(nint**)nativeDevice)[23]; // IDirect3DDevice9::CreateTexture
        nint nativeTexture;
        Marshal.ThrowExceptionForHR(createTexture(nativeDevice, width, height, 1, RenderTarget, A8R8G8B8, DefaultPool, &nativeTexture, &sharedHandle));
        var texture = new ComReference(nativeTexture);
        try
        {
            var getSurface = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)(*(nint**)nativeTexture)[18]; // IDirect3DTexture9::GetSurfaceLevel
            nint surface;
            Marshal.ThrowExceptionForHR(getSurface(nativeTexture, 0, &surface));
            return new(texture, new ComReference(surface));
        }
        catch { texture.Dispose(); throw; }
    }

    public void Dispose() => device.Dispose();

    internal sealed class SharedSurface(ComReference texture, ComReference surface) : IDisposable
    {
        internal nint Pointer => surface.DangerousGetHandle();
        public void Dispose() { surface.Dispose(); texture.Dispose(); }
    }

    internal sealed class ComReference : SafeHandleZeroOrMinusOneIsInvalid
    {
        internal ComReference(nint pointer) : base(true) => SetHandle(pointer);
        protected override bool ReleaseHandle() { Marshal.Release(handle); return true; }
    }
}
