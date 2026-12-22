// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using SDL;
using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.KHR;

namespace Kne.GraphicsPrototype.WindowProbe;

// One deliberately synchronous probe, not the frame scheduler. Require one
// family for graphics and present and report unsupported configurations.
internal unsafe sealed class VulkanOutput : IOutput
{
    private readonly Vk vk = Vk.GetApi();
    private Instance instance;
    private PhysicalDevice physical;
    private Device device;
    private Queue queue;
    private uint family;
    private KhrSurface? wsi;
    private SurfaceKHR surface;
    private KhrSwapchain? swap;
    private SwapchainKHR chain;
    private Image[] images = [];
    private CommandPool pool;
    private CommandBuffer buffer;
    private Fence acquired;
    private PixelSample? sample;

    internal VulkanOutput(SDL_Window* window, uint width, uint height)
    {
        try
        {
            uint count;
            byte** names = SDL3.SDL_Vulkan_GetInstanceExtensions(&count);
            Program.Require(names != null && count > 0, "WSI extensions");
            for (int i = 0; i < count; i++)
                Console.WriteLine($"WSI={Marshal.PtrToStringUTF8((nint)names[i])}");
            var application = new ApplicationInfo { SType = StructureType.ApplicationInfo, ApiVersion = Vk.Version10 };
            var create = new InstanceCreateInfo
            {
                SType = StructureType.InstanceCreateInfo, PApplicationInfo = &application,
                EnabledExtensionCount = count, PpEnabledExtensionNames = names
            };
            Check(vk.CreateInstance(&create, null, out instance), "instance");
            if (!vk.TryGetInstanceExtension(instance, out wsi)) throw new NotSupportedException("VK_KHR_surface");
            VkSurfaceKHR_T* native;
            Program.Require(SDL3.SDL_Vulkan_CreateSurface(window, (VkInstance_T*)instance.Handle, null, &native), "SDL surface");
            surface = new((ulong)native);
            SelectQueue();
            CreateDevice();
            CreateChain(width, height);

            var poolInfo = new CommandPoolCreateInfo
            {
                SType = StructureType.CommandPoolCreateInfo, QueueFamilyIndex = family
            };
            Check(vk.CreateCommandPool(device, &poolInfo, null, out pool), "command pool");
            var allocation = new CommandBufferAllocateInfo
            {
                SType = StructureType.CommandBufferAllocateInfo, Level = CommandBufferLevel.Primary,
                CommandPool = pool, CommandBufferCount = 1
            };
            Check(vk.AllocateCommandBuffers(device, &allocation, out buffer), "command buffer");
            var fence = new FenceCreateInfo { SType = StructureType.FenceCreateInfo };
            Check(vk.CreateFence(device, &fence, null, out acquired), "acquire fence");
        }
        catch { Dispose(); throw; }
    }

    internal static void Check(Result result, string operation)
    {
        if (result != Result.Success) throw new InvalidOperationException($"{operation}: {result}");
    }

    private void SelectQueue()
    {
        uint count;
        Check(vk.EnumeratePhysicalDevices(instance, &count, null), "adapter count");
        var adapters = new PhysicalDevice[count];
        fixed (PhysicalDevice* p = adapters)
            Check(vk.EnumeratePhysicalDevices(instance, &count, p), "adapters");
        foreach (var adapter in adapters)
        {
            vk.GetPhysicalDeviceProperties(adapter, out var props);
            if (props.DeviceType == PhysicalDeviceType.Cpu) continue;
            uint n;
            vk.GetPhysicalDeviceQueueFamilyProperties(adapter, &n, null);
            var queues = new QueueFamilyProperties[n];
            fixed (QueueFamilyProperties* q = queues) vk.GetPhysicalDeviceQueueFamilyProperties(adapter, &n, q);
            for (uint i = 0; i < n; i++)
            {
                if ((queues[i].QueueFlags & QueueFlags.GraphicsBit) == 0) continue;
                Check(wsi!.GetPhysicalDeviceSurfaceSupport(adapter, i, surface, out var present), "present family");
                if (!present) continue;
                physical = adapter;
                family = i;
                Console.WriteLine($"Vulkan {Marshal.PtrToStringUTF8((nint)props.DeviceName)} id={props.VendorID:X4}:{props.DeviceID:X4} api={props.ApiVersion >> 22}.{(props.ApiVersion >> 12) & 1023}.{props.ApiVersion & 4095} driver={props.DriverVersion} queue={i}");
                return;
            }
        }
        throw new NotSupportedException("No hardware graphics + present family");
    }

    private void CreateDevice()
    {
        float priority = 1;
        var q = new DeviceQueueCreateInfo
        {
            SType = StructureType.DeviceQueueCreateInfo, QueueFamilyIndex = family, QueueCount = 1, PQueuePriorities = &priority
        };
        fixed (byte* name = "VK_KHR_swapchain\0"u8)
        {
            var extension = name;
            var create = new DeviceCreateInfo
            {
                SType = StructureType.DeviceCreateInfo, PQueueCreateInfos = &q, QueueCreateInfoCount = 1,
                PpEnabledExtensionNames = &extension, EnabledExtensionCount = 1
            };
            Check(vk.CreateDevice(physical, &create, null, out device), "device with VK_KHR_swapchain");
        }
        vk.GetDeviceQueue(device, family, 0, out queue);
        if (!vk.TryGetDeviceExtension(instance, device, out swap)) throw new NotSupportedException("swapchain functions");
    }

    private void CreateChain(uint width, uint height)
    {
        Check(wsi!.GetPhysicalDeviceSurfaceCapabilities(physical, surface, out var caps), "capabilities");
        var usage = ImageUsageFlags.TransferDstBit | ImageUsageFlags.ColorAttachmentBit;
        if (Program.SampleColor)
        {
            usage |= ImageUsageFlags.TransferSrcBit;
            sample = new PixelSample(vk, physical, device);
        }
        if ((caps.SupportedUsageFlags & usage) != usage ||
            (caps.SupportedCompositeAlpha & CompositeAlphaFlagsKHR.OpaqueBitKhr) == 0)
            throw new NotSupportedException("opaque transfer target");
        uint n;
        Check(wsi.GetPhysicalDeviceSurfaceFormats(physical, surface, &n, null), "format count");
        var formats = new SurfaceFormatKHR[n];
        fixed (SurfaceFormatKHR* p = formats)
            Check(wsi.GetPhysicalDeviceSurfaceFormats(physical, surface, &n, p), "formats");
        var format = formats.First(f => f.Format == Format.B8G8R8A8Unorm && (int)f.ColorSpace == 0);
        var extent = caps.CurrentExtent;
        if (extent.Width == uint.MaxValue)
            extent = new(Math.Clamp(width, caps.MinImageExtent.Width, caps.MaxImageExtent.Width),
                Math.Clamp(height, caps.MinImageExtent.Height, caps.MaxImageExtent.Height));
        if (extent.Width == 0 || extent.Height == 0) throw new InvalidOperationException("zero extent");
        uint desired = caps.MinImageCount + 1;
        var info = new SwapchainCreateInfoKHR
        {
            SType = StructureType.SwapchainCreateInfoKhr, Surface = surface,
            MinImageCount = caps.MaxImageCount == 0 ? desired : Math.Min(desired, caps.MaxImageCount),
            ImageFormat = format.Format, ImageColorSpace = format.ColorSpace, ImageExtent = extent,
            ImageArrayLayers = 1, ImageUsage = usage, ImageSharingMode = SharingMode.Exclusive,
            PreTransform = caps.CurrentTransform, CompositeAlpha = CompositeAlphaFlagsKHR.OpaqueBitKhr,
            PresentMode = PresentModeKHR.FifoKhr, Clipped = true
        };
        Check(swap!.CreateSwapchain(device, &info, null, out chain), "swapchain");
        Check(swap.GetSwapchainImages(device, chain, &n, null), "image count");
        images = new Image[n];
        fixed (Image* p = images) Check(swap.GetSwapchainImages(device, chain, &n, p), "images");
        Console.WriteLine($"swap={extent.Width}x{extent.Height} format={format.Format} color={format.ColorSpace} FIFO images={n}");
    }

    public void Show(bool red)
    {
        // Acquire on a fence and finish the one clear before presentation.
        // No binary semaphore is recycled across pending presentations.
        const ulong timeout = 5_000_000_000;
        uint index;
        Check(swap!.AcquireNextImage(device, chain, timeout, default, acquired, &index), "acquire");
        Check(vk.WaitForFences(device, 1, in acquired, true, timeout), "image available");
        Check(vk.ResetFences(device, 1, in acquired), "reset fence");
        Check(vk.ResetCommandPool(device, pool, 0), "reset pool");
        var begin = new CommandBufferBeginInfo { SType = StructureType.CommandBufferBeginInfo };
        Check(vk.BeginCommandBuffer(buffer, &begin), "begin");
        var range = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1);
        var barrier = new ImageMemoryBarrier
        {
            SType = StructureType.ImageMemoryBarrier, OldLayout = ImageLayout.Undefined,
            NewLayout = ImageLayout.TransferDstOptimal, DstAccessMask = AccessFlags.TransferWriteBit,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            Image = images[index], SubresourceRange = range
        };
        vk.CmdPipelineBarrier(buffer, PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.TransferBit,
            0, 0, null, 0, null, 1, &barrier);
        var color = new ClearColorValue(red ? 1f : 0f, .25f, red ? 0f : 1f, 1f);
        vk.CmdClearColorImage(buffer, images[index], ImageLayout.TransferDstOptimal, &color, 1, &range);
        sample?.Record(buffer, barrier);
        barrier.OldLayout = sample == null ? ImageLayout.TransferDstOptimal : ImageLayout.TransferSrcOptimal;
        barrier.NewLayout = ImageLayout.PresentSrcKhr;
        barrier.SrcAccessMask = sample == null ? AccessFlags.TransferWriteBit : AccessFlags.TransferReadBit;
        barrier.DstAccessMask = 0;
        vk.CmdPipelineBarrier(buffer, PipelineStageFlags.TransferBit, PipelineStageFlags.BottomOfPipeBit,
            0, 0, null, 0, null, 1, &barrier);
        Check(vk.EndCommandBuffer(buffer), "end");
        var cmd = buffer;
        var submit = new SubmitInfo { SType = StructureType.SubmitInfo, CommandBufferCount = 1, PCommandBuffers = &cmd };
        Check(vk.QueueSubmit(queue, 1, &submit, acquired), "submit");
        Check(vk.WaitForFences(device, 1, in acquired, true, timeout), "clear complete");
        Check(vk.ResetFences(device, 1, in acquired), "reset submit fence");
        if (sample != null)
        {
            sample.ReadAfterFence();
            sample.Dispose();
            sample = null;
        }
        var current = chain;
        var present = new PresentInfoKHR
        {
            SType = StructureType.PresentInfoKhr, SwapchainCount = 1, PSwapchains = &current, PImageIndices = &index
        };
        Check(swap.QueuePresent(queue, &present), "present");
    }

    public void TestSkia() =>
        SkiaProbe.Vulkan(vk, instance.Handle, physical.Handle, device.Handle, queue.Handle, family);

    public void Dispose()
    {
        if (device.Handle != 0)
        {
            vk.DeviceWaitIdle(device);
            sample?.Dispose();
            if (acquired.Handle != 0) vk.DestroyFence(device, acquired, null);
            if (pool.Handle != 0) vk.DestroyCommandPool(device, pool, null);
            if (chain.Handle != 0) swap!.DestroySwapchain(device, chain, null);
            swap?.Dispose();
            vk.DestroyDevice(device, null);
        }
        if (surface.Handle != 0)
            SDL3.SDL_Vulkan_DestroySurface((VkInstance_T*)instance.Handle, (VkSurfaceKHR_T*)surface.Handle, null);
        wsi?.Dispose();
        if (instance.Handle != 0) vk.DestroyInstance(instance, null);
        vk.Dispose();
    }
}
