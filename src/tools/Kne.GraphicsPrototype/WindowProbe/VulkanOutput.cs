// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using SDL;
using Kne.GraphicsPrototype.Adapter;
using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.KHR;

namespace Kne.GraphicsPrototype.WindowProbe;

// The small clear probe and the scene renderer share WSI discovery. Only
// the former waits synchronously for each clear and owns a sample pixel.
internal unsafe sealed partial class VulkanOutput : IOutput
{
    private readonly FaultPlan? plan;
    private readonly Vk vk = Vk.GetApi();
    private Instance instance;
    private PhysicalDevice physical;
    private Device device;
    private Queue queue;
    private uint family, presentFamily;
    private Queue presentation;
    private Extent2D extent;
    private KhrSurface? wsi;
    private SurfaceKHR surface;
    private KhrSwapchain? swap;
    private SwapchainKHR chain;
    private Image[] images = [];
    private CommandPool pool;
    private CommandBuffer buffer;
    private Fence acquired;
    private PixelSample? sample;

    internal VulkanOutput(SDL_Window* window, uint width, uint height, bool scene = false, bool validation = false, bool capture = false, float white = 1, FaultPlan? plan = null)
    {
        try
        {
            this.plan = plan;
            plan?.Step("instance");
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
            uint available;
            Check(vk.EnumerateInstanceExtensionProperties((byte*)null, &available, null), "loader extensions");
            var extensions = new ExtensionProperties[available];
            fixed (ExtensionProperties* ptr = extensions)
                Check(vk.EnumerateInstanceExtensionProperties((byte*)null, &available, ptr), "loader extensions");
            var supported = extensions.Select(e => Marshal.PtrToStringUTF8((nint)e.ExtensionName)).ToHashSet();
            for (int i = 0; i < count; ++i)
                if (!supported.Contains(Marshal.PtrToStringUTF8((nint)names[i]))) throw new NotSupportedException("SDL WSI extension");
            if (white > 1 && !supported.Contains("VK_EXT_swapchain_colorspace"))
                throw new NotSupportedException("VK_EXT_swapchain_colorspace required for scRGB");

            var enabled = stackalloc byte*[(int)count + 4];
            for (int i = 0; i < count; ++i) enabled[i] = names[i];
            fixed (byte* color = "VK_EXT_swapchain_colorspace\0"u8)
            fixed (byte* properties = "VK_KHR_get_physical_device_properties2"u8)
            fixed (byte* capabilities = "VK_KHR_get_surface_capabilities2"u8)
            fixed (byte* maintenance = "VK_KHR_surface_maintenance1"u8)
            fixed (byte* layer = "VK_LAYER_KHRONOS_validation\0"u8)
            {
                if (white > 1)
                {
                    enabled[create.EnabledExtensionCount++] = color;
                }
                flexible = plan is { ExactSize: false } && supported.Contains("VK_KHR_get_physical_device_properties2") &&
                    supported.Contains("VK_KHR_get_surface_capabilities2") && supported.Contains("VK_KHR_surface_maintenance1");
                if (flexible)
                {
                    enabled[create.EnabledExtensionCount++] = properties;
                    enabled[create.EnabledExtensionCount++] = capabilities;
                    enabled[create.EnabledExtensionCount++] = maintenance;
                }
                create.PpEnabledExtensionNames = enabled;
                var name = layer;
                if (validation)
                {
                    create.PpEnabledLayerNames = &name;
                    create.EnabledLayerCount = 1;
                }
                Check(vk.CreateInstance(&create, null, out instance), "instance (loader, WSI, requested layers)");
            }
            if (!vk.TryGetInstanceExtension(instance, out wsi)) throw new NotSupportedException("VK_KHR_surface");
            plan?.Step("surface");
            VkSurfaceKHR_T* native;
            Program.Require(SDL3.SDL_Vulkan_CreateSurface(window, (VkInstance_T*)instance.Handle, null, &native), "SDL surface");
            surface = new((ulong)native);
            whiteLevel = white;
            plan?.Step("adapter");
            SelectQueue(scene);
            plan?.Step("device");
            CreateDevice();
            CreateChain(width, height, scene, capture);
            if (scene) return;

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

    private bool deviceLost;
    private void Check(Result result, string operation)
    {
        if (result == Result.ErrorDeviceLost) deviceLost = true;
        CheckResult(result, operation);
    }

    internal static void CheckResult(Result result, string operation)
    {
        if (result == Result.Success) return;
        var loss = result switch
        {
            Result.ErrorOutOfDateKhr => OutputLoss.Outdated,
            Result.ErrorSurfaceLostKhr => OutputLoss.Surface,
            _ => OutputLoss.Device
        };
        throw new OutputFault(operation, result.ToString(), loss);
    }

    internal Extent2D Size => extent;

    private void SelectQueue(bool scene)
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
            uint extensions;
            Check(vk.EnumerateDeviceExtensionProperties(adapter, (byte*)null, &extensions, null), "device extensions");
            var list = new ExtensionProperties[extensions];
            fixed (ExtensionProperties* ptr = list)
                Check(vk.EnumerateDeviceExtensionProperties(adapter, (byte*)null, &extensions, ptr), "device extensions");
            if (!list.Any(e => Marshal.PtrToStringUTF8((nint)e.ExtensionName) == "VK_KHR_swapchain")) continue;

            uint graphics = uint.MaxValue, display = uint.MaxValue;
            for (uint i = 0; i < n; i++)
            {
                bool draws = (queues[i].QueueFlags & QueueFlags.GraphicsBit) != 0;
                Check(wsi!.GetPhysicalDeviceSurfaceSupport(adapter, i, surface, out var present), "present family");
                if (draws && present) { graphics = display = i; break; }
                if (draws) graphics = i;
                if (present) display = i;
            }
            if (graphics != uint.MaxValue && display != uint.MaxValue && (scene || graphics == display))
            {
                if (scene)
                {
                    vk.GetPhysicalDeviceFormatProperties(adapter, Format.R8G8B8A8Unorm, out var texture);
                    const FormatFeatureFlags sampling = FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.SampledImageFilterLinearBit;
                    if ((texture.OptimalTilingFeatures & sampling) != sampling) continue;
                    vk.GetPhysicalDeviceFormatProperties(adapter, Sdr, out var sdr);
                    var required = FormatFeatureFlags.ColorAttachmentBlendBit | (Intermediate ? sampling : 0);
                    if ((sdr.OptimalTilingFeatures & required) != required) continue;
                    vk.GetPhysicalDeviceFormatProperties(adapter, Linear, out var linear);
                    if (LinearOutput && (linear.OptimalTilingFeatures & FormatFeatureFlags.ColorAttachmentBlendBit) == 0) continue;
                }
                plan?.Step("queue");
                physical = adapter;
                flexible = flexible && list.Any(e => Marshal.PtrToStringUTF8((nint)e.ExtensionName) ==
                    "VK_KHR_swapchain_maintenance1") && SupportsMaintenance();
                family = graphics;
                timestampBits = queues[graphics].TimestampValidBits;
                timestampPeriod = props.Limits.TimestampPeriod;
                presentFamily = display;
                Console.WriteLine($"Vulkan {Marshal.PtrToStringUTF8((nint)props.DeviceName)} id={props.VendorID:X4}:{props.DeviceID:X4} api={props.ApiVersion >> 22}.{(props.ApiVersion >> 12) & 1023}.{props.ApiVersion & 4095} driver={props.DriverVersion} queue={family} present={presentFamily}");
                return;
            }
        }
        throw new NotSupportedException("No hardware adapter with swapchain, graphics, presentation and required formats");
    }

    private void CreateDevice()
    {
        float priority = 1;
        var q = new DeviceQueueCreateInfo
        {
            SType = StructureType.DeviceQueueCreateInfo, QueueFamilyIndex = family, QueueCount = 1, PQueuePriorities = &priority
        };
        var queues = stackalloc DeviceQueueCreateInfo[2];
        queues[0] = queues[1] = q;
        queues[1].QueueFamilyIndex = presentFamily;
        fixed (byte* name = "VK_KHR_swapchain\0"u8)
        {
            var extension = stackalloc byte*[2];
            extension[0] = name;
            var create = new DeviceCreateInfo
            {
                SType = StructureType.DeviceCreateInfo, PQueueCreateInfos = queues, QueueCreateInfoCount = family == presentFamily ? 1u : 2u,
                PpEnabledExtensionNames = extension, EnabledExtensionCount = 1
            };
            fixed (byte* maintenance = "VK_KHR_swapchain_maintenance1"u8)
            {
                var feature = new PhysicalDeviceSwapchainMaintenance1FeaturesKHR(
                    StructureType.PhysicalDeviceSwapchainMaintenance1FeaturesKhr, swapchainMaintenance1: true);
                if (flexible)
                {
                    extension[create.EnabledExtensionCount++] = maintenance;
                    create.PNext = &feature;
                }
                Check(vk.CreateDevice(physical, &create, null, out device), "device with VK_KHR_swapchain");
            }
            plan?.Log.Add("device");
            plan?.Log.Add("queues", family == presentFamily ? 1 : 2);
        }
        vk.GetDeviceQueue(device, family, 0, out queue);
        vk.GetDeviceQueue(device, presentFamily, 0, out presentation);
        if (!vk.TryGetDeviceExtension(instance, device, out swap)) throw new NotSupportedException("swapchain functions");
    }

    private void CreateChain(uint width, uint height, bool scene, bool capture, Extent2D previous = default)
    {
        Check(wsi!.GetPhysicalDeviceSurfaceCapabilities(physical, surface, out var caps), "capabilities");
        var usage = ImageUsageFlags.ColorAttachmentBit;
        if (!scene) usage |= ImageUsageFlags.TransferDstBit;
        if (capture && whiteLevel <= 1) usage |= ImageUsageFlags.TransferSrcBit;
        if (Program.SampleColor)
        {
            usage |= ImageUsageFlags.TransferSrcBit;
            sample = new PixelSample(vk, physical, device);
        }
        if ((caps.SupportedUsageFlags & usage) != usage ||
            (caps.SupportedCompositeAlpha & CompositeAlphaFlagsKHR.OpaqueBitKhr) == 0)
            throw new NotSupportedException($"opaque target usage={usage}");
        if (scene) Console.WriteLine($"limits images={caps.MinImageCount}..{caps.MaxImageCount} extent={caps.MinImageExtent.Width}x{caps.MinImageExtent.Height}..{caps.MaxImageExtent.Width}x{caps.MaxImageExtent.Height} usage={usage}");
        uint n;
        Check(wsi.GetPhysicalDeviceSurfaceFormats(physical, surface, &n, null), "format count");
        var formats = new SurfaceFormatKHR[n];
        fixed (SurfaceFormatKHR* p = formats)
            Check(wsi.GetPhysicalDeviceSurfaceFormats(physical, surface, &n, p), "formats");
        plan?.Step("format");
        var format = formats.FirstOrDefault(f => whiteLevel > 1
            ? f.Format == Format.R16G16B16A16Sfloat && f.ColorSpace == ColorSpaceKHR.SpaceExtendedSrgbLinearExt
            : f.Format == Format.B8G8R8A8Unorm && f.ColorSpace == ColorSpaceKHR.SpaceSrgbNonlinearKhr);
        if (format.Format == Format.Undefined) throw new NotSupportedException($"No WSI format for white={whiteLevel}");
        extent = caps.CurrentExtent;
        if (extent.Width == uint.MaxValue)
            extent = new(Math.Clamp(width, caps.MinImageExtent.Width, caps.MaxImageExtent.Width),
                Math.Clamp(height, caps.MinImageExtent.Height, caps.MaxImageExtent.Height));
        if (extent.Width == 0 || extent.Height == 0) throw new OutputFault("extent", "zero extent", OutputLoss.Outdated);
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
        // Concurrent WSI images need no ownership transfer between families.
        var families = stackalloc uint[2] { family, presentFamily };
        if (family != presentFamily)
        {
            info.ImageSharingMode = SharingMode.Concurrent;
            info.PQueueFamilyIndices = families;
            info.QueueFamilyIndexCount = 2;
        }
        var scaling = new SwapchainPresentScalingCreateInfoKHR(StructureType.SwapchainPresentScalingCreateInfoKhr,
            scalingBehavior: PresentScalingFlagsKHR.OneToOneBitKhr, presentGravityX: PresentGravityFlagsKHR.MinBitKhr,
            presentGravityY: PresentGravityFlagsKHR.MinBitKhr);
        reusable = false;
        capacity = extent;
        if (flexible && TryReserve(previous, out var larger))
        {
            capacity = larger;
            info.ImageExtent = capacity;
            info.PNext = &scaling;
        }
        plan?.Step("swapchain");
        var result = swap!.CreateSwapchain(device, &info, null, out chain);
        if (reusable && result is Result.ErrorFeatureNotPresent or Result.ErrorInitializationFailed)
        {
            // The scaling hint is optional. Do not retry device or surface loss.
            reusable = false;
            info.PNext = null;
            capacity = info.ImageExtent = extent;
            result = swap.CreateSwapchain(device, &info, null, out chain);
        }
        if (result != Result.Success) chain = default;
        Check(result, "swapchain");
        plan?.Log.Add("chain");
        Check(swap.GetSwapchainImages(device, chain, &n, null), "image count");
        images = new Image[n];
        fixed (Image* p = images) Check(swap.GetSwapchainImages(device, chain, &n, p), "images");
        Console.WriteLine($"swap={extent.Width}x{extent.Height} format={format.Format} color={format.ColorSpace} FIFO images={n} capacity={capacity.Width}x{capacity.Height}");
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
            if (deviceLost || vk.DeviceWaitIdle(device) == Result.ErrorDeviceLost) bridge?.Abandon();
            ReleaseScene();
            sample?.Dispose();
            if (acquired.Handle != 0) vk.DestroyFence(device, acquired, null);
            if (pool.Handle != 0) vk.DestroyCommandPool(device, pool, null);
            if (chain.Handle != 0) { swap!.DestroySwapchain(device, chain, null); plan?.Log.Remove("chain"); }
            swap?.Dispose();
            vk.DestroyDevice(device, null);
            plan?.Log.Remove("queues", family == presentFamily ? 1 : 2);
            plan?.Log.Remove("device");
        }
        if (surface.Handle != 0)
            SDL3.SDL_Vulkan_DestroySurface((VkInstance_T*)instance.Handle, (VkSurfaceKHR_T*)surface.Handle, null);
        wsi?.Dispose();
        if (instance.Handle != 0) vk.DestroyInstance(instance, null);
        vk.Dispose();
    }
}
