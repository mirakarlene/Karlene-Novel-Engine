// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.KHR;

namespace KNE.Graphics.Vulkan;

// The small clear probe and the scene renderer share WSI discovery. Only
// the former waits synchronously for each clear and owns a sample pixel.
internal unsafe sealed partial class VulkanOutput : IOutput
{
    private readonly OutputDiagnostics? plan;
    private readonly SurfaceRequest request;
    public DeviceResources Resources { get; }
    private readonly VulkanDevice driver;
    private readonly VulkanDeviceSlot? slot;
    private readonly Type platform;
    internal bool ReuseOnClose { private get; set; }
    private bool disposed;
    private Extent2D extent;
    private Vk vk => driver.vk;
    private Instance instance => driver.instance;
    private PhysicalDevice physical => driver.physical;
    private Device device => driver.device;
    private Queue queue => driver.queue;
    private uint family => driver.family;
    private Queue presentation => driver.presentation;
    private KhrSurface? wsi => driver.wsi;
    private SurfaceKHR surface => driver.surface;
    private KhrSwapchain? swap => driver.swap;
    private uint presentFamily => driver.presentFamily;
    private SwapchainKHR chain;
    private PresentTiming? feedback;
    private PresentModeKHR presentMode;
    private Image[] images = [];
    private CommandPool pool;
    private CommandBuffer buffer;
    private Fence acquired;
    private PixelSample? sample;

    private void Sample(string point) => request.Sample?.Invoke(point, allocated);

    public SurfaceInfo Info { get; private set; } = null!;

    internal VulkanOutput(KNE.Graphics.Abstractions.IExplicitWindow window, SurfaceRequest request,
        OutputDiagnostics? plan = null, SkiaLayer? layer = null, VulkanDeviceSlot? slot = null)
    {
        request.Validate();
        if (request.Samples != 0) throw new NotSupportedException("Single sample only");
        this.request = request;
        Resources = new(request.Limits);
        this.plan = plan;
        Layer = layer;
        whiteLevel = request.White;
        this.slot = slot;
        platform = window.GetType();
        driver = slot?.Open(window, request, plan) ?? new(window, request, plan);
        try
        {
            Sample("device");
            CreateChain((uint)request.Width, (uint)request.Height, request.Scene, request.Readback);
            Sample("chain");
            bool scene = request.Scene;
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
        // The size can change after SDL dispatch but before acquire/present.
        // Never reuse a rejected swapchain, even if its old capacity still fits.
        if (result == Result.ErrorOutOfDateKhr) RefreshPending = true;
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

    private void CheckOwner()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (owner != Environment.CurrentManagedThreadId) throw new InvalidOperationException("Vulkan owner thread");
    }

    private void CreateChain(uint width, uint height, bool scene, bool capture, Extent2D previous = default)
    {
        Check(wsi!.GetPhysicalDeviceSurfaceCapabilities(physical, surface, out var caps), "capabilities");
        var usage = ImageUsageFlags.ColorAttachmentBit;
        if (!scene) usage |= ImageUsageFlags.TransferDstBit;
        if (capture && whiteLevel <= 1) usage |= ImageUsageFlags.TransferSrcBit;
        if (request.SampleColor)
        {
            usage |= ImageUsageFlags.TransferSrcBit;
            sample = new PixelSample(vk, physical, device);
        }
        if ((caps.SupportedUsageFlags & usage) != usage ||
            (caps.SupportedCompositeAlpha & CompositeAlphaFlagsKHR.OpaqueBitKhr) == 0)
            throw new NotSupportedException($"opaque target usage={usage}");
        if (scene) KNE.Graphics.Backends.OutputLog.Write?.Invoke($"limits images={caps.MinImageCount}..{caps.MaxImageCount} extent={caps.MinImageExtent.Width}x{caps.MinImageExtent.Height}..{caps.MaxImageExtent.Width}x{caps.MaxImageExtent.Height} usage={usage}");
        uint n;
        presentMode = PresentModeKHR.FifoKhr;
        // Only the isolated player probe opts into MAILBOX. Recheck each
        // replacement surface and reject an unsupported run instead of
        // silently reporting FIFO samples as MAILBOX.
        bool mailbox = request.VSync && AppContext.TryGetSwitch("KNE.ProbeMailbox", out var enabled) && enabled;
        if (!request.VSync || mailbox)
        {
            Check(wsi.GetPhysicalDeviceSurfacePresentModes(physical, surface, &n, null), "present mode count");
            var modes = new PresentModeKHR[n];
            fixed (PresentModeKHR* ptr = modes)
                Check(wsi.GetPhysicalDeviceSurfacePresentModes(physical, surface, &n, ptr), "present modes");
            presentMode = mailbox ? PresentModeKHR.MailboxKhr : PresentModeKHR.ImmediateKhr;
            if (Array.IndexOf(modes, presentMode, 0, (int)n) < 0)
                throw new NotSupportedException(mailbox ? "MAILBOX presentation is unavailable on this surface" :
                    "Immediate presentation is unavailable on this surface");
        }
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
        uint desired = request.PreferredImages == 0 ? caps.MinImageCount + 1 :
            Math.Max(caps.MinImageCount, request.PreferredImages);
        var info = new SwapchainCreateInfoKHR
        {
            SType = StructureType.SwapchainCreateInfoKhr, Surface = surface,
            MinImageCount = caps.MaxImageCount == 0 ? desired : Math.Min(desired, caps.MaxImageCount),
            ImageFormat = format.Format, ImageColorSpace = format.ColorSpace, ImageExtent = extent,
            ImageArrayLayers = 1, ImageUsage = usage, ImageSharingMode = SharingMode.Exclusive,
            PreTransform = caps.CurrentTransform, CompositeAlpha = CompositeAlphaFlagsKHR.OpaqueBitKhr,
            PresentMode = presentMode, Clipped = true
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
        if (driver.flexible && TryReserve(previous, out var larger))
        {
            capacity = larger;
            info.ImageExtent = capacity;
            info.PNext = &scaling;
        }
        plan?.Step("swapchain");
        // A recreated surface can advertise different timing features.
        // No ID, domain or pending report survives a swapchain replacement.
        feedback = request.Scene && PresentTiming.Requested ? PresentTiming.TryCreate(driver) : null;
        if (feedback != null) info.Flags |= (SwapchainCreateFlagsKHR)0x240; // PRESENT_TIMING | PRESENT_ID_2
        var result = swap!.CreateSwapchain(device, &info, null, out chain);
        if (feedback != null && result is Result.ErrorFeatureNotPresent or Result.ErrorInitializationFailed)
        {
            feedback.Disable(-4);
            feedback = null;
            info.Flags &= ~(SwapchainCreateFlagsKHR)0x240;
            result = swap.CreateSwapchain(device, &info, null, out chain);
        }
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
        feedback?.Start(chain);
        plan?.Log.Add("chain");
        Check(swap.GetSwapchainImages(device, chain, &n, null), "image count");
        images = new Image[n];
        fixed (Image* p = images) Check(swap.GetSwapchainImages(device, chain, &n, p), "images");
        Info = new(OutputMode.Vulkan, driver.Adapter, (int)extent.Width, (int)extent.Height, format.Format.ToString(),
            (int)n, 0, mailbox ? "MAILBOX" : request.VSync ? "FIFO" : "Immediate", Intermediate ? "BGRA8" : "none", scene ? slots.Length : 0);
        if (AppContext.GetData("KNE.ProbeChain") is Action<string, int> observe)
            observe(Info.Sync, (int)n);
        KNE.Graphics.Backends.OutputLog.Write?.Invoke($"swap={extent.Width}x{extent.Height} format={format.Format} color={format.ColorSpace} {Info.Sync} images={n} capacity={capacity.Width}x{capacity.Height}");
    }

    public void Show(bool red)
    {
        CheckOwner();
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
        Sample("clear-before-present");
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

    public void TestSkia()
    {
        CheckOwner();
        VulkanProbe.Vulkan(vk, instance.Handle, physical.Handle, device.Handle, queue.Handle, family);
    }

    public void Dispose()
    {
        if (disposed) return;
        if (owner != Environment.CurrentManagedThreadId) throw new InvalidOperationException("Vulkan owner thread");
        disposed = true;
        bool reusable = false;
        if (device.Handle != 0)
        {
            var status = deviceLost ? Result.ErrorDeviceLost : vk.DeviceWaitIdle(device);
            if (status == Result.ErrorDeviceLost) bridge?.Abandon();
            reusable = ReuseOnClose && status == Result.Success;
            ReleaseScene();
            sample?.Dispose();
            if (acquired.Handle != 0) vk.DestroyFence(device, acquired, null);
            if (pool.Handle != 0) vk.DestroyCommandPool(device, pool, null);
            if (chain.Handle != 0) { swap!.DestroySwapchain(device, chain, null); plan?.Log.Remove("chain"); }
        }
        if (reusable && slot != null) slot.Return(driver, platform, request, plan);
        else driver.Dispose();
        Sample("retired");
    }
}
