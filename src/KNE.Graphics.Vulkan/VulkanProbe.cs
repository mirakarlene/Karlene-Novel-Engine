// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Silk.NET.Vulkan;
using SkiaSharp;

namespace KNE.Graphics.Vulkan;

internal static unsafe class VulkanProbe
{
    internal static void Vulkan(Vk api, nint instance, nint physical, nint device, nint queue, uint family)
    {
        // Keep the callback and all borrowed handles alive past the last GPU
        // submit. Probe an independent GPU target on the *same* queue. Import
        // of a swapchain image with explicit layout hand-off is a later test.
        GRVkGetProcedureAddressDelegate get = (name, inst, dev) =>
        {
            return dev != 0
                ? (nint)api.GetDeviceProcAddr(new Device(dev), name).Handle
                : (nint)api.GetInstanceProcAddr(new Instance(inst), name).Handle;
        };
        // Explicit descriptors are necessary with the pinned native build.
        // Advertise only the WSI subset used here, no optional device features.
        PhysicalDeviceFeatures enabled = default;
        using var extensions = GRVkExtensions.Create(get, instance, physical,
            ["VK_KHR_surface", "VK_KHR_win32_surface"], ["VK_KHR_swapchain"]);
        if (extensions == null) throw new NotSupportedException("Skia Vulkan extensions");
        using var backend = new GRVkBackendContext
        {
            VkInstance = instance, VkPhysicalDevice = physical, VkDevice = device, VkQueue = queue,
            GraphicsQueueIndex = family, MaxAPIVersion = Vk.Version10,
            Extensions = extensions, VkPhysicalDeviceFeatures = (nint)(&enabled),
            GetProcedureAddress = get
        };
        using var context = GRContext.CreateVulkan(backend) ?? throw new NotSupportedException("Skia Vulkan context");
        using var surface = SKSurface.Create(context, false, new SKImageInfo(64, 64, SKColorType.Bgra8888));
        Draw(context, surface);
    }

    private static void Draw(GRContext context, SKSurface? surface)
    {
        if (surface?.Context == null) throw new NotSupportedException("No GPU surface");
        surface.Canvas.Clear(SKColors.Teal);
        surface.Flush();
        context.Submit(true);
        KNE.Graphics.Backends.OutputLog.Write?.Invoke($"native={SkiaSharpVersion.Native} Skia={context.Backend} GPU surface=ok thread={Environment.CurrentManagedThreadId}");
    }
}
