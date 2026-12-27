// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Windows;
using System.Windows.Interop;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Backends;
using KNE.Graphics.Output;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace KNE.Tests.Phase9;

// A single BGRA allocation shared with the WPF compositor. Lock before the
// producer writes, and release the producer's import before destroying it.
internal abstract class PreviewTexture(OutputMode api) : OutputDiagnostics(api, new(), new(), false, true), IDisposable
{
    private ID3D11Device? device;
    private ID3D11Texture2D? texture;
    private Direct3D9SurfaceDevice? bridge;
    private Direct3D9SurfaceDevice.SharedSurface? surface;
    protected nint Device => device!.NativePointer;
    protected nint Texture => texture!.NativePointer;
    protected nint Handle { get; private set; }
    internal D3DImage Image { get; } = new();
    internal int Copies { get; private set; }

    internal void Attach(nint hwnd, int width, int height)
    {
        D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport,
            [FeatureLevel.Level_11_0], out device).CheckError();
        texture = device!.CreateTexture2D(new Texture2DDescription
        {
            Width = width, Height = height, ArraySize = 1, MipLevels = 1,
            Format = Format.B8G8R8A8_UNorm, SampleDescription = new(1, 0),
            BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource, MiscFlags = ResourceOptionFlags.Shared
        });
        using var resource = texture.QueryInterface<IDXGIResource>();
        Handle = resource.SharedHandle;
        bridge = new(hwnd, PreviewChild.MonitorFromWindow(hwnd, 2)); // nearest monitor also for off-screen tests
        surface = bridge.OpenSurface(Handle, (uint)width, (uint)height);
        Image.Lock();
        try { Image.SetBackBuffer(D3DResourceType.IDirect3DSurface9, surface.Pointer); }
        finally { Image.Unlock(); }
    }

    protected Int32Rect Region { get; private set; }

    // Only complete, replaceable snapshots of one surface in one dispatcher
    // turn qualify. Never collapse input, resource mutations or story steps.
    // Earlier snapshots may have changed other pixels, so copy the full result.
    internal void PresentLatest(SceneWindow gpu, ReadOnlySpan<DrawingFrame> snapshots)
    {
        if (snapshots.IsEmpty) return;
        var latest = snapshots[^1];
        Present(() => gpu.Present(latest));
    }

    internal void Present(Action submit, Int32Rect? damage = null)
    {
        if (!Image.IsFrontBufferAvailable) throw new InvalidOperationException("WPF front buffer unavailable");
        // A new allocation has no retained pixels. Missing damage information
        // also means a full frame, never a guess based on the last draw call.
        var full = new Int32Rect(0, 0, Image.PixelWidth, Image.PixelHeight);
        Region = Copies == 0 ? full : damage ?? full;
        if (Region.Width <= 0 || Region.Height <= 0 || Region.X < 0 || Region.Y < 0 ||
            Region.X > full.Width - Region.Width || Region.Y > full.Height - Region.Height)
            throw new ArgumentOutOfRangeException(nameof(damage));
        Image.Lock();
        try
        {
            submit();
            Image.AddDirtyRect(Region);
            Copies++;
        }
        finally { Image.Unlock(); }
    }

    internal override void OnStep(string name) { }
    // Diagnostic readback only, outside the measured handoff. This catches
    // swapped channels or a vertically mirrored frame even with WPF hidden.
    internal byte[] ReadPixels()
    {
        var desc = texture!.Description;
        desc.BindFlags = BindFlags.None;
        desc.MiscFlags = ResourceOptionFlags.None;
        desc.Usage = ResourceUsage.Staging;
        desc.CPUAccessFlags = CpuAccessFlags.Read;
        using var buffer = device!.CreateTexture2D(desc);
        var context = device.ImmediateContext;
        context.CopyResource(buffer, texture);
        var map = context.Map(buffer, 0, MapMode.Read);
        try
        {
            int stride = desc.Width * 4;
            var data = new byte[stride * desc.Height];
            for (int y = 0; y < desc.Height; y++)
                System.Runtime.InteropServices.Marshal.Copy(map.DataPointer + y * (int)map.RowPitch, data, y * stride, stride);
            return data;
        }
        finally { context.Unmap(buffer, 0); }
    }
    internal override OutputLoss? Loss(string stage) => null;
    internal override bool Refresh(string stage) => false;
    protected abstract void Detach();

    public void Dispose()
    {
        try
        {
            if (surface != null)
            {
                Image.Lock();
                try { Image.SetBackBuffer(D3DResourceType.IDirect3DSurface9, 0); }
                finally { Image.Unlock(); }
            }
        }
        finally
        {
            try { Detach(); }
            finally
            {
                surface?.Dispose();
                bridge?.Dispose();
                texture?.Dispose();
                device?.Dispose();
            }
        }
    }
}
#endif
