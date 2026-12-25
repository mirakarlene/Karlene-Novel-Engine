// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;

namespace KNE.Graphics.Vulkan;

// Owned by one render thread within one window-system lifetime. A borrower
// takes exclusive ownership. A second simultaneous window gets its own device.
// Keep no window, callback, project, fault queue or pixel buffer between uses.
internal sealed class VulkanDeviceSlot : IDisposable
{
    private readonly int owner = Environment.CurrentManagedThreadId;
    private (Type, bool, bool, float, bool, bool, int?) key;
    private VulkanDevice? idle;
    private bool closed;

    private void CheckThread()
    {
        if (owner != Environment.CurrentManagedThreadId)
            throw new InvalidOperationException("Vulkan owner thread");
    }

    internal VulkanDevice Open(IExplicitWindow window, SurfaceRequest request, OutputDiagnostics? plan)
    {
        CheckThread();
        ObjectDisposedException.ThrowIf(closed, this);
        var previous = idle;
        idle = null;
        if (previous != null)
        {
            try
            {
                if (key == Key(window.GetType(), request, plan) && previous.Attach(window, plan)) return previous;
            }
            catch { previous.Dispose(); throw; }
            previous.Dispose();
        }
        return new(window, request, plan);
    }

    private static (Type, bool, bool, float, bool, bool, int?) Key(Type platform, SurfaceRequest request, OutputDiagnostics? plan)
        => (platform, request.Scene, request.Validation, request.White, request.EnableColorSpace,
            request.ExactSize || plan?.ExactSize == true, plan?.AdapterIndex);

    internal void Return(VulkanDevice device, Type platform, SurfaceRequest request, OutputDiagnostics? plan)
    {
        CheckThread();
        if (closed || idle != null) { device.Dispose(); return; }
        device.Detach();
        key = Key(platform, request, plan);
        idle = device;
    }

    public void Dispose()
    {
        CheckThread();
        closed = true;
        idle?.Dispose();
        idle = null;
    }
}
