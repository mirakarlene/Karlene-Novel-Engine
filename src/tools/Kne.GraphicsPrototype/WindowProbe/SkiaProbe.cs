// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using SDL;
using Silk.NET.Vulkan;
using SkiaSharp;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe class SkiaProbe
{
    internal static void Gl(int width, int height)
    {
        using var functions = GRGlInterface.CreateOpenGl(name => SDL3.SDL_GL_GetProcAddress(name));
        using var context = GRContext.CreateGl(functions) ?? throw new NotSupportedException("Skia GL context");
        using var target = new GRBackendRenderTarget(width, height, 0, 8, new GRGlFramebufferInfo(0, 0x8058)); // GL_RGBA8
        using var surface = SKSurface.Create(context, target, GRSurfaceOrigin.BottomLeft, SKColorType.Rgba8888);
        Draw(context, surface);
    }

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
        Console.WriteLine($"native={SkiaSharpVersion.Native} Skia={context.Backend} GPU surface=ok thread={Environment.CurrentManagedThreadId}");
    }
}
