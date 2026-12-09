// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using SharpGen.Runtime;
using Vortice.Direct3D11;
using Vortice.DXGI;
using VeldridTexture = Veldrid.Texture;

namespace KNE;

internal sealed class DirectXShaderOutput : IDisposable
{
    private readonly Action invalidate;
    private ID3D11Texture2D? texture;
    private ID3D11DeviceContext? context;
    private nint devicePointer, handle;
    private uint width, height;
    private int revision, attachedRevision = -1;
    private Direct3D9SurfaceDevice? attachedDevice;
    private Direct3D9SurfaceDevice.SharedSurface? attachedSurface;
    private bool locked, disposed;

    internal D3DImage Image { get; } = new();
    internal bool Rejected { get; private set; }

    internal DirectXShaderOutput(Action invalidate)
    {
        this.invalidate = invalidate;
        Image.IsFrontBufferAvailableChanged += FrontBufferChanged;
    }

    // The dispatcher locks WPF before posting the copy. The worker exclusively
    // accesses the immediate context until it signals completion to the dispatcher.
    internal bool TryBegin()
    {
        locked = TryLockImage();
        return locked;
    }

    internal bool TryCopy(Veldrid.BackendInfoD3D11 backend, VeldridTexture source)
    {
        try
        {
            if (texture == null || devicePointer != backend.Device || width != source.Width || height != source.Height)
            {
                using var timing = RuntimeProfile.Measure("gpu.d3dimage.allocate", "directx", (long)source.Width * source.Height * 4);
                Marshal.AddRef(backend.Device);
                using var device = new ID3D11Device(backend.Device);
                ReleaseRenderTarget();
                texture = device.CreateTexture2D(new Texture2DDescription
                {
                    Width = (int)source.Width, Height = (int)source.Height, ArraySize = 1, MipLevels = 1,
                    Format = Format.B8G8R8A8_UNorm, SampleDescription = new(1, 0),
                    BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource, MiscFlags = ResourceOptionFlags.Shared
                });
                using var resource = texture.QueryInterface<IDXGIResource>();
                handle = resource.SharedHandle;
                nint contextPointer = device.ImmediateContext?.NativePointer ?? 0;
                if (contextPointer == 0 || handle == 0) throw new NotSupportedException("The D3D11 surface cannot be shared.");

                // Disposing Vortice's temporary device wrapper also disposes its cached context.
                Marshal.AddRef(contextPointer);
                context = new ID3D11DeviceContext(contextPointer);
                devicePointer = backend.Device;
                width = source.Width;
                height = source.Height;
                revision++;
            }

            nint pointer = backend.GetTexturePointer(source);
            if (pointer == 0) throw new NotSupportedException("The D3D11 output texture is unavailable.");
            Marshal.AddRef(pointer);
            using var input = new ID3D11Texture2D(pointer);
            context!.CopyResource(texture, input);
            // Submit the copy before WPF consumes the shared allocation.
            context.Flush();
            return true;
        }
        catch (Exception error) when (CanFallback(error))
        {
            Reject(error);
            return false;
        }
    }

    internal bool TryPresent(Direct3D9SurfaceDevice device)
    {
        if (!Image.IsFrontBufferAvailable) return false;
        if (attachedRevision != revision || attachedDevice != device)
        {
            var surface = device.OpenSurface(handle, width, height);
            try { Image.SetBackBuffer(D3DResourceType.IDirect3DSurface9, surface.Pointer, enableSoftwareFallback: false); }
            catch { surface.Dispose(); throw; }
            attachedSurface?.Dispose();
            attachedSurface = surface;
            attachedDevice = device;
            attachedRevision = revision;
        }
        Image.AddDirtyRect(new Int32Rect(0, 0, (int)width, (int)height));
        return true;
    }

    internal void End()
    {
        try { if (disposed) Detach(); }
        finally { locked = false; Image.Unlock(); }
    }

    internal void Reject(Exception error)
    {
        Rejected = true;
        EngineDiagnostics.Trace("Вывод шейдера DirectX", error.GetBaseException().Message);
    }

    internal static bool CanFallback(Exception error) => error is COMException or SharpGenException or Veldrid.VeldridException or
        DllNotFoundException or EntryPointNotFoundException or NotSupportedException or InvalidOperationException or ArgumentException;

    private void FrontBufferChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        attachedRevision = -1;
        invalidate();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Image.IsFrontBufferAvailableChanged -= FrontBufferChanged;
        // A scene change can remove the output while the worker still has a copy in flight.
        // End detaches it after the job returns and before unlocking WPF.
        if (locked) return;
        bool acquired = TryLockImage();
        try { Detach(acquired); }
        finally { if (acquired) Image.Unlock(); }
    }

    private bool TryLockImage()
    {
        if (Image.TryLock(new Duration(TimeSpan.Zero))) return true;
        // D3DImage.LockImpl in WPF increments its lock count even on timeout.
        // Balance it so the next frame can acquire the image after composition.
        try { Image.Unlock(); }
        catch (InvalidOperationException) { /* A WPF version can leave the count unchanged on timeout. */ }
        return false;
    }

    private void Detach(bool canSetBackBuffer = true)
    {
        // If composition is still holding the lock, WPF keeps its own surface
        // reference until it discards this image. Releasing our references cannot block the UI.
        try { if (canSetBackBuffer && attachedSurface != null) Image.SetBackBuffer(D3DResourceType.IDirect3DSurface9, 0); }
        finally
        {
            attachedSurface?.Dispose();
            ReleaseRenderTarget();
        }
    }

    private void ReleaseRenderTarget()
    {
        texture?.Dispose();
        texture = null;
        context?.Dispose();
        context = null;
    }
}
