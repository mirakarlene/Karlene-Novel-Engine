// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Silk.NET.Vulkan;
using KNE.Graphics.Abstractions;
using Buffer = Silk.NET.Vulkan.Buffer;
using Image = Silk.NET.Vulkan.Image;

namespace KNE.Graphics.Vulkan;

internal unsafe sealed partial class VulkanOutput
{
    private ulong allocated;
    private readonly Stack<Action> releases = new();

    // Allocations and handles have different lifetimes. Bind first, then
    // register cleanup in dependency order, including partial startup failure.
    private (DeviceMemory Memory, Action Release) Allocate(MemoryRequirements req, MemoryPropertyFlags flags)
    {
        vk.GetPhysicalDeviceMemoryProperties(physical, out var props);
        for (int i = 0; i < props.MemoryTypeCount; ++i)
        {
            if ((req.MemoryTypeBits & (1u << i)) == 0 || (props.MemoryTypes[i].PropertyFlags & flags) != flags) continue;
            var alloc = new MemoryAllocateInfo(StructureType.MemoryAllocateInfo, allocationSize: req.Size, memoryTypeIndex: (uint)i);
            Check(vk.AllocateMemory(device, &alloc, null, out var memory), "allocate");
            allocated += req.Size;
            return (memory, () =>
            {
                vk.FreeMemory(device, memory, null);
                allocated -= req.Size;
            });
        }
        throw new NotSupportedException($"memory {flags}");
    }

    private (Buffer Buffer, DeviceMemory Memory) Host(ulong bytes, BufferUsageFlags usage, Stack<Action> cleanup)
    {
        var info = new BufferCreateInfo(StructureType.BufferCreateInfo, size: bytes, usage: usage);
        Check(vk.CreateBuffer(device, &info, null, out var b), "buffer");
        try
        {
            vk.GetBufferMemoryRequirements(device, b, out var req);
            var (memory, release) = Allocate(req, MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit);
            cleanup.Push(release);
            Check(vk.BindBufferMemory(device, b, memory, 0), "buffer memory");
            return (b, memory);
        }
        finally { cleanup.Push(() => vk.DestroyBuffer(device, b, null)); }
    }

    // The device uses ordinary, non-dedicated allocations. Only uploaded
    // RGBA textures share a binding contract. Never pool targets or staging.
    private sealed class TextureLease(MemoryRequirements requirements, DeviceMemory memory, Action release)
    {
        private Action? free = release;
        internal DeviceMemory Memory => memory;

        internal bool Matches(MemoryRequirements request) =>
            requirements.Size == request.Size && requirements.Alignment == request.Alignment &&
            requirements.MemoryTypeBits == request.MemoryTypeBits;

        internal Action Detach()
        {
            var owner = free ?? throw new InvalidOperationException("Texture memory already detached");
            free = null;
            return owner;
        }

        internal void Release() => free?.Invoke();
    }

    private TextureLease TakeTextureMemory(Extent2D size, MemoryRequirements req)
    {
        TextureLease? next = null;
        bool eligible = !deviceLost && !disposed && req.Size is >= 1048576 and <= 16777216;
#if KNE_CHURN_PROBE
        eligible &= !disableRecycling;
#endif
        // Replace drained both frame slots and detached Skia. Move a single
        // block directly between equal images. No spare survives the call.
        if (eligible)
            Resources.TryRecycleTexture<Resident>((long)req.Size, old =>
            {
                if (old.Width != size.Width || old.Height != size.Height || !old.Lease.Matches(req)) return false;
                next = new(req, old.Lease.Memory, old.Lease.Detach());
                return true;
            });
#if KNE_CHURN_PROBE
        ObserveAllocation(req.Size, next != null);
#endif
        if (next != null) return next;
        var block = Allocate(req, MemoryPropertyFlags.DeviceLocalBit);
        return new(req, block.Memory, block.Release);
    }

    private static ImageSubresourceRange Color => new(ImageAspectFlags.ColorBit, 0, 1, 0, 1);
    private Image CreateImage(Extent2D size, Format format, ImageUsageFlags usage, out SkiaSharp.GRVkAlloc allocation,
        Stack<Action> cleanup, bool target, out TextureLease? lease)
    {
        lease = null;
        var info = new ImageCreateInfo(StructureType.ImageCreateInfo, imageType: ImageType.Type2D, format: format,
            extent: new(size.Width, size.Height, 1), mipLevels: 1, arrayLayers: 1, samples: SampleCountFlags.Count1Bit,
            usage: usage | ImageUsageFlags.SampledBit);
        Check(vk.CreateImage(device, &info, null, out var image), "image");
        plan?.Log.Add("image");
        try
        {
            vk.GetImageMemoryRequirements(device, image, out var req);
            Resources.CheckAllocation(checked((long)req.Size), target);
            DeviceMemory memory;
            if (target)
            {
                var block = Allocate(req, MemoryPropertyFlags.DeviceLocalBit);
                memory = block.Memory;
                cleanup.Push(block.Release);
            }
            else
            {
                lease = TakeTextureMemory(size, req);
                memory = lease.Memory;
                cleanup.Push(lease.Release);
#if KNE_CHURN_PROBE
                if (failBind)
                {
                    Console.WriteLine("reject transferred binding");
                    Check(Result.ErrorOutOfDeviceMemory, "test binding");
                }
#endif
            }
            Check(vk.BindImageMemory(device, image, memory, 0), "image memory");
            allocation = new() { Memory = memory.Handle, Size = req.Size };
            return image;
        }
        finally { cleanup.Push(() => { vk.DestroyImage(device, image, null); plan?.Log.Remove("image"); }); }
    }

    private ImageView View(Image image, Format format, Stack<Action>? cleanup = null)
    {
        var info = new ImageViewCreateInfo(StructureType.ImageViewCreateInfo, image: image,
            viewType: ImageViewType.Type2D, format: format, subresourceRange: Color);
        Check(vk.CreateImageView(device, &info, null, out var view), "view");
        (cleanup ?? releases).Push(() => vk.DestroyImageView(device, view, null));
        return view;
    }

    private void Barrier(CommandBuffer cmd, Image image, ImageLayout from, ImageLayout to,
        AccessFlags src, AccessFlags dst, PipelineStageFlags start, PipelineStageFlags end)
    {
        if (active != null) active.Barriers++;
        var change = new ImageMemoryBarrier(StructureType.ImageMemoryBarrier, srcAccessMask: src, dstAccessMask: dst,
            oldLayout: from, newLayout: to, srcQueueFamilyIndex: Vk.QueueFamilyIgnored,
            dstQueueFamilyIndex: Vk.QueueFamilyIgnored, image: image, subresourceRange: Color);
        vk.CmdPipelineBarrier(cmd, start, end, 0, 0, null, 0, null, 1, &change);
    }

    public void Replace(IReadOnlyList<TextureRequest> requests, IReadOnlyDictionary<Asset, Pixels> decoded, CancellationToken token)
    {
        CheckOwner();
        // Replacement is a publication boundary, never part of Present.
        // Wait for both frame slots before recycling descriptors and slot 0.
        Drain();
        bridge?.ClearImports();
        textures = Resources.Replace(requests, decoded, Upload, token);
        fallback = textures.Values.First().Descriptor;
    }

    private static void Free(Stack<Action> cleanup)
    {
        while (cleanup.TryPop(out var release)) release();
    }

    private readonly record struct Attachment(Image Image, SkiaSharp.GRVkAlloc Allocation);

    private DeviceResources.Entry<Attachment> AttachmentFor(ImageUsageFlags usage)
    {
        var cleanup = new Stack<Action>();
        try
        {
            var image = CreateImage(extent, Sdr, usage, out var allocation, cleanup, true, out _);
            return new(new(image, allocation), checked((long)allocation.Size), () => Free(cleanup));
        }
        catch { Free(cleanup); throw; }
    }

    private void LoadOpening(IReadOnlyDictionary<Asset, Pixels> assets)
    {
        var requests = DeviceResources.Describe(assets);
        long start = Timing == null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
        // A bounded diagnostic experiment, only on the fresh device. Normal
        // replacement retains the original transactional upload and rollback.
        if (Timing?.BatchOpening == true)
        {
            long total = assets.Values.Sum(p => (long)p.Rgba.Length);
            if (total > 16 * 1024 * 1024) throw new InvalidDataException("Opening batch exceeds 16 MiB");
            var staging = new Stack<Action>();
            try
            {
                BeginUpload();
                textures = Resources.Replace(requests, assets, p => Upload(p, staging), default);
                SubmitUpload(total);
            }
            finally { Free(staging); }
        }
        else textures = Resources.Replace(requests, assets, Upload, default);
        if (Timing != null) Timing.UploadTicks = System.Diagnostics.Stopwatch.GetTimestamp() - start;
    }

    private void BeginUpload()
    {
        var slot = slots[0];
        Begin(slot);
        if (slot.Trace == null) return;
        vk.CmdResetQueryPool(slot.Cmd, slot.Timestamps, 0, 2);
        vk.CmdWriteTimestamp(slot.Cmd, PipelineStageFlags.TopOfPipeBit, slot.Timestamps, 0);
    }

    private void SubmitUpload(long size)
    {
        var slot = slots[0];
        var cmd = slot.Cmd;
        if (slot.Trace != null) vk.CmdWriteTimestamp(cmd, PipelineStageFlags.BottomOfPipeBit, slot.Timestamps, 1);
        Check(vk.EndCommandBuffer(cmd), "upload end");
        var submit = new SubmitInfo(StructureType.SubmitInfo, commandBufferCount: 1, pCommandBuffers: &cmd);
        Check(vk.ResetFences(device, 1, in slot.Done), "upload fence");
        Check(vk.QueueSubmit(queue, 1, &submit, slot.Done), "upload");
        long start = Timing == null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
        try { Wait(slot); }
        catch
        {
            // Staging must stay alive even when the bounded fence wait expires.
            if (!deviceLost) vk.DeviceWaitIdle(device);
            throw;
        }
        if (Timing == null) return;
        Timing.UploadSubmissions++;
        Timing.UploadWaitTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
        if (slot.Trace != null) Timing.Transfers.Add((size, ReadTimes(slot, 2)[1]));
    }

    private DeviceResources.Entry<Resident> Upload(Pixels pixels) => Upload(pixels, null);

    private DeviceResources.Entry<Resident> Upload(Pixels pixels, Stack<Action>? batch)
    {
        var staging = batch ?? new Stack<Action>();
        var cleanup = new Stack<Action>();
        var slot = slots[0];
        var cmd = slot.Cmd;
        try
        {
            if (batch == null) BeginUpload();
            ulong size = (ulong)pixels.Rgba.Length;
            if (size != 4UL * pixels.Width * pixels.Height) throw new InvalidDataException("RGBA size");
            var (source, memory) = Host(size, BufferUsageFlags.TransferSrcBit, staging);
            void* data;
            Check(vk.MapMemory(device, memory, 0, size, 0, &data), "map upload");
            try { pixels.Rgba.CopyTo(new Span<byte>(data, checked((int)size))); }
            finally { vk.UnmapMemory(device, memory); }
            const Format format = Format.R8G8B8A8Unorm;
            // Ganesh requires both transfer capabilities for borrowed sampled
            // textures. Importing the image itself issues no transfer.
            const ImageUsageFlags uploadUsage = ImageUsageFlags.TransferDstBit | ImageUsageFlags.TransferSrcBit;
            var image = CreateImage(new(pixels.Width, pixels.Height), format, uploadUsage, out var allocation, cleanup, false, out var lease);
            Barrier(cmd, image, ImageLayout.Undefined, ImageLayout.TransferDstOptimal, 0, AccessFlags.TransferWriteBit,
                PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.TransferBit);
            var copy = new BufferImageCopy(imageSubresource: new(ImageAspectFlags.ColorBit, 0, 0, 1),
                imageExtent: new(pixels.Width, pixels.Height, 1));
            vk.CmdCopyBufferToImage(cmd, source, image, ImageLayout.TransferDstOptimal, 1, &copy);
            Barrier(cmd, image, ImageLayout.TransferDstOptimal, ImageLayout.ShaderReadOnlyOptimal,
                AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit, PipelineStageFlags.TransferBit, PipelineStageFlags.FragmentShaderBit);
            Timing?.Uploaded(pixels);
            var descriptor = Bind(View(image, format, cleanup));
            cleanup.Push(() => vk.FreeDescriptorSets(device, descriptors, 1, in descriptor));
            if (Resources.Stats.Uploads == 0) Sample("texture-recorded");
            if (batch == null) SubmitUpload((long)size);
            var info = new SkiaSharp.GRVkImageInfo
            {
                Image=image.Handle, Alloc=allocation, ImageTiling=(uint)ImageTiling.Optimal,
                ImageLayout=(uint)ImageLayout.ShaderReadOnlyOptimal, Format=(uint)format,
                ImageUsageFlags=(uint)(uploadUsage | ImageUsageFlags.SampledBit),
                SampleCount=1, LevelCount=1, CurrentQueueFamily=family, SharingMode=(uint)SharingMode.Exclusive
            };
            return new(new(descriptor,info,(int)pixels.Width,(int)pixels.Height,lease!), checked((long)allocation.Size), () => Free(cleanup));
        }
        catch
        {
            if (!deviceLost) vk.DeviceWaitIdle(device);
            Free(cleanup);
            throw;
        }
        finally { if (batch == null) Free(staging); }
    }
}
