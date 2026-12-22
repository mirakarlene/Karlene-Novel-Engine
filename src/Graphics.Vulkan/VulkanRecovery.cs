// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Silk.NET.Vulkan;

namespace Graphics.Vulkan;

internal unsafe sealed partial class VulkanOutput
{
    public void Rebuild(int w, int h, OutputLoss loss)
    {
        if (w <= 0 || h <= 0) throw new ArgumentOutOfRangeException(nameof(w));
        uint width = (uint)w, height = (uint)h;
        if (owner != Environment.CurrentManagedThreadId) throw new InvalidOperationException("Vulkan owner thread");
        if (loss == OutputLoss.Device) throw new InvalidOperationException("Device must be replaced");
        plan?.Step("rebuild");
        Check(vk.DeviceWaitIdle(device), "retire surface");
        bridge?.ReleaseTargets();
        // A resize can keep the WSI images and their presentation semaphores.
        // A fault at unchanged size, including OUT_OF_DATE, always retires them.
        var previous = extent;
        bool keep = loss == OutputLoss.Outdated && !RefreshPending && (width != extent.Width || height != extent.Height) &&
            reusable && Fits(capacity, new(width, height));
        int checkpoint = keep ? chainResources : deviceResources;
        while (releases.Count > checkpoint) releases.Pop()();
        if (keep)
        {
            extent = new(width, height);
            Info = Info with { Width = w, Height = h };
            CreateTargets(Capture != null);
            return;
        }
        swap!.DestroySwapchain(device, chain, null);
        plan?.Log.Remove("chain");
        chain = default;
        if (loss == OutputLoss.Surface)
        {
            driver.ReplaceSurface();
            Check(wsi!.GetPhysicalDeviceSurfaceSupport(physical, presentFamily, surface, out var supported), "restored queue");
            if (!supported) throw new OutputFault("queue", "No presentation on restored surface");
        }
        // Recreate baked viewports, framebuffers, completion semaphores
        // and borrowed targets. Rebind the existing descriptor slots only
        // after their previous submissions have retired.
        CreateChain(width, height, true, request.Readback, loss == OutputLoss.Surface ? default : previous);
        CreateSignals();
        CreateTargets(Capture != null);
        RefreshPending = false;
    }
}
