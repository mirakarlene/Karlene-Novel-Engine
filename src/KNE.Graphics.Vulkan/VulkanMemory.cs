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

    private static ImageSubresourceRange Color => new(ImageAspectFlags.ColorBit, 0, 1, 0, 1);
    private Image CreateImage(Extent2D size, Format format, ImageUsageFlags usage) =>
        CreateImage(size, format, usage, out _);

    private Image CreateImage(Extent2D size, Format format, ImageUsageFlags usage, out SkiaSharp.GRVkAlloc allocation)
    {
        var info = new ImageCreateInfo(StructureType.ImageCreateInfo, imageType: ImageType.Type2D, format: format,
            extent: new(size.Width, size.Height, 1), mipLevels: 1, arrayLayers: 1, samples: SampleCountFlags.Count1Bit,
            usage: usage | ImageUsageFlags.SampledBit);
        Check(vk.CreateImage(device, &info, null, out var image), "image");
        plan?.Log.Add("image");
        try
        {
            vk.GetImageMemoryRequirements(device, image, out var req);
            var (memory, release) = Allocate(req, MemoryPropertyFlags.DeviceLocalBit);
            releases.Push(release);
            Check(vk.BindImageMemory(device, image, memory, 0), "image memory");
            allocation = new() { Memory = memory.Handle, Size = req.Size };
            return image;
        }
        finally { releases.Push(() => { vk.DestroyImage(device, image, null); plan?.Log.Remove("image"); }); }
    }

    private ImageView View(Image image, Format format)
    {
        var info = new ImageViewCreateInfo(StructureType.ImageViewCreateInfo, image: image,
            viewType: ImageViewType.Type2D, format: format, subresourceRange: Color);
        Check(vk.CreateImageView(device, &info, null, out var view), "view");
        releases.Push(() => vk.DestroyImageView(device, view, null));
        return view;
    }

    private void Barrier(CommandBuffer cmd, Image image, ImageLayout from, ImageLayout to,
        AccessFlags src, AccessFlags dst, PipelineStageFlags start, PipelineStageFlags end)
    {
        var change = new ImageMemoryBarrier(StructureType.ImageMemoryBarrier, srcAccessMask: src, dstAccessMask: dst,
            oldLayout: from, newLayout: to, srcQueueFamilyIndex: Vk.QueueFamilyIgnored,
            dstQueueFamilyIndex: Vk.QueueFamilyIgnored, image: image, subresourceRange: Color);
        vk.CmdPipelineBarrier(cmd, start, end, 0, 0, null, 0, null, 1, &change);
    }

    private void Upload(IReadOnlyDictionary<Asset, Pixels> assets)
    {
        var staging = new Stack<Action>();
        var slot = slots[0];
        var cmd = slot.Cmd;
        try
        {
            Begin(slot);
            foreach (var (asset, pixels) in assets)
            {
                ulong size = (ulong)pixels.Rgba.Length;
                if (size != 4UL * pixels.Width * pixels.Height) throw new InvalidDataException("RGBA size");
                var (source, memory) = Host(size, BufferUsageFlags.TransferSrcBit, staging);
                void* data;
                Check(vk.MapMemory(device, memory, 0, size, 0, &data), "map upload");
                try { pixels.Rgba.CopyTo(new Span<byte>(data, checked((int)size))); }
                finally { vk.UnmapMemory(device, memory); }
                const Format format = Format.R8G8B8A8Unorm;
                var image = CreateImage(new(pixels.Width, pixels.Height), format, ImageUsageFlags.TransferDstBit);
                Barrier(cmd, image, ImageLayout.Undefined, ImageLayout.TransferDstOptimal, 0, AccessFlags.TransferWriteBit,
                    PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.TransferBit);
                var copy = new BufferImageCopy(imageSubresource: new(ImageAspectFlags.ColorBit, 0, 0, 1),
                    imageExtent: new(pixels.Width, pixels.Height, 1));
                vk.CmdCopyBufferToImage(cmd, source, image, ImageLayout.TransferDstOptimal, 1, &copy);
                Barrier(cmd, image, ImageLayout.TransferDstOptimal, ImageLayout.ShaderReadOnlyOptimal,
                    AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit, PipelineStageFlags.TransferBit, PipelineStageFlags.FragmentShaderBit);
                Timing?.Uploaded(pixels);
                textures.Add(asset, Bind(View(image, format)));
                if (textures.Count == 1) Sample("texture-recorded");
            }
            Check(vk.EndCommandBuffer(cmd), "upload end");
            var submit = new SubmitInfo(StructureType.SubmitInfo, commandBufferCount: 1, pCommandBuffers: &cmd);
            Check(vk.ResetFences(device, 1, in slot.Done), "upload fence");
            Check(vk.QueueSubmit(queue, 1, &submit, slot.Done), "upload");
            Wait(slot);
        }
        catch { if (!deviceLost) vk.DeviceWaitIdle(device); throw; }
        finally { while (staging.TryPop(out var release)) release(); }
    }
}
