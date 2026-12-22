// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Kne.GraphicsPrototype.Adapter;
using SDL;
using Silk.NET.OpenGL;
using Silk.NET.Vulkan;
using static SDL.SDL3;

namespace Kne.GraphicsPrototype.WindowProbe;

internal sealed class AllocationLog
{
    internal readonly Dictionary<string, int> Created = new(), Released = new();
    internal void Add(string kind, int count = 1) => Created[kind] = Created.GetValueOrDefault(kind) + count;
    internal void Remove(string kind, int count = 1) => Released[kind] = Released.GetValueOrDefault(kind) + count;
    internal bool Balanced => Created.Keys.Union(Released.Keys).All(k => Created.GetValueOrDefault(k) == Released.GetValueOrDefault(k));
}

internal sealed class CaptureBuffer
{
    // One active readback at a time in this single-threaded diagnostic.
    // The test copies its expected frame before the next capture.
    internal byte[] Frame = [], BottomUp = [], Reference = [];
    internal static byte[] Size(ref byte[] data, int bytes) => data.Length == bytes ? data : data = new byte[bytes];
}

// One queue per test case. Never change process-wide loader settings.
internal sealed class FaultPlan(CancellationToken token, Queue<string> faults, OutputMode api, AllocationLog log, CaptureBuffer buffer, bool validation, bool exactSize = false)
{
    internal bool Validation => validation;
    internal bool ExactSize => exactSize;
    internal CaptureBuffer Buffer => buffer;
    internal AllocationLog Log => log;
    internal string Stage { get; private set; } = "loader";
    internal bool Take(string name)
    {
        token.ThrowIfCancellationRequested();
        if (!faults.TryPeek(out var fault) || fault != $"{api}/{name}") return false;
        Console.WriteLine($"injected={faults.Dequeue()}");
        return true;
    }

    internal void Step(string name)
    {
        Stage = name;
        if (Take(name)) throw new OutputFault(name, "injected");
        if (name == "submitted" && api == OutputMode.Vulkan && Take("device-lost"))
            VulkanOutput.CheckResult(Result.ErrorDeviceLost, name);
        if (name is "acquire" or "present")
        {
            if (Take(name + "-outdated")) VulkanOutput.CheckResult(Result.ErrorOutOfDateKhr, name);
            if (Take(name + "-surface")) VulkanOutput.CheckResult(Result.ErrorSurfaceLostKhr, name);
        }
    }
}

internal unsafe sealed partial class VulkanOutput
{
    internal void Rebuild(SDL_Window* window, uint width, uint height, OutputLoss loss)
    {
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
            CreateTargets(Capture != null);
            return;
        }
        swap!.DestroySwapchain(device, chain, null);
        plan?.Log.Remove("chain");
        chain = default;
        if (loss == OutputLoss.Surface)
        {
            SDL_Vulkan_DestroySurface((VkInstance_T*)instance.Handle, (VkSurfaceKHR_T*)surface.Handle, null);
            surface = default;
            VkSurfaceKHR_T* native;
            if (!SDL_Vulkan_CreateSurface(window, (VkInstance_T*)instance.Handle, null, &native))
                throw new OutputFault("restore surface", SDL_GetError() ?? "SDL surface");
            surface = new((ulong)native);
            Check(wsi!.GetPhysicalDeviceSurfaceSupport(physical, presentFamily, surface, out var supported), "restored queue");
            if (!supported) throw new OutputFault("queue", "No presentation on restored surface");
        }
        // Recreate baked viewports, framebuffers, completion semaphores
        // and borrowed targets. Rebind the existing descriptor slots only
        // after their previous submissions have retired.
        CreateChain(width, height, true, true, loss == OutputLoss.Surface ? default : previous);
        CreateSignals();
        CreateTargets(Capture != null);
        RefreshPending = false;
    }
}

internal unsafe sealed partial class GlOutput
{
    internal void Rebuild(int w, int h)
    {
        Current();
        plan?.Step("rebuild");
        if (width == w && height == h) return;
        ReleaseSkiaTarget();
        gl.DeleteFramebuffer(framebuffer);
        gl.DeleteTexture(target);
        plan?.Log.Remove("texture");
        framebuffer = target = 0;
        width = w;
        height = h;
        gl.UseProgram(program);
        gl.Uniform2(Location("p.viewport"), (float)width, (float)height);
        CreateTarget();
    }
}
