// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Numerics;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Vulkan;
using Silk.NET.Vulkan;
using VkImage = Silk.NET.Vulkan.Image;

namespace KNE.Tests.Phase9;

internal sealed unsafe class PreviewTextureVulkan() : PreviewTexture(OutputMode.Vulkan), IVulkanTarget
{
    private Vk? api;
    private Device owner;
    private VkImage target;
    private DeviceMemory memory;

    private static void Check(Result result)
    {
        if (result != Result.Success) throw new InvalidOperationException("Vulkan import: " + result);
    }

    private void Import(Vk vk, PhysicalDevice physical, Device device, Extent2D size)
    {
        // IDXGIResource.SharedHandle is a borrowed KMT handle. It is valid
        // only while the original D3D11 texture is alive. Never CloseHandle it.
        api = vk;
        owner = device;
        const ExternalMemoryHandleTypeFlags kind = ExternalMemoryHandleTypeFlags.D3D11TextureKmtBit;
        var properties = new MemoryWin32HandlePropertiesKHR(StructureType.MemoryWin32HandlePropertiesKhr);
        var query = (delegate* unmanaged[Stdcall]<Device, ExternalMemoryHandleTypeFlags, nint,
            MemoryWin32HandlePropertiesKHR*, Result>)vk.GetDeviceProcAddr(device, "vkGetMemoryWin32HandlePropertiesKHR").Handle;
        if (query == null) throw new NotSupportedException("VK_KHR_external_memory_win32");
        Check(query(device, kind, Handle, &properties));
        var external = new ExternalMemoryImageCreateInfo(StructureType.ExternalMemoryImageCreateInfo, handleTypes: kind);
        var create = new ImageCreateInfo(StructureType.ImageCreateInfo, pNext: &external,
            imageType: ImageType.Type2D, format: Format.B8G8R8A8Unorm, extent: new(size.Width, size.Height, 1),
            mipLevels: 1, arrayLayers: 1, samples: SampleCountFlags.Count1Bit, tiling: ImageTiling.Optimal,
            usage: ImageUsageFlags.TransferDstBit | ImageUsageFlags.ColorAttachmentBit | ImageUsageFlags.SampledBit);
        Check(vk.CreateImage(device, in create, null, out target));
        vk.GetImageMemoryRequirements(device, target, out var req);
        uint types = req.MemoryTypeBits & properties.MemoryTypeBits;
        if (types == 0) throw new NotSupportedException("No compatible D3D11 memory type");
        var dedicated = new MemoryDedicatedAllocateInfo(StructureType.MemoryDedicatedAllocateInfo, image: target);
        var import = new ImportMemoryWin32HandleInfoKHR(StructureType.ImportMemoryWin32HandleInfoKhr,
            pNext: &dedicated, handleType: kind, handle: Handle);
        var alloc = new MemoryAllocateInfo(StructureType.MemoryAllocateInfo, &import, req.Size, (uint)BitOperations.TrailingZeroCount(types));
        Check(vk.AllocateMemory(device, in alloc, null, out memory));
        Check(vk.BindImageMemory(device, target, memory, 0));
    }

    public void Record(Vk vk, PhysicalDevice physical, Device device, uint family, CommandBuffer cmd, VkImage source, Extent2D extent)
    {
        if (target.Handle == 0) Import(vk, physical, device, extent);
        if (owner.Handle != device.Handle || extent.Width != Image.PixelWidth || extent.Height != Image.PixelHeight)
            throw new InvalidOperationException("Stale external image");
        // Discard only on first use. Later partial copies must retain all
        // texels outside the dirty rectangle across external ownership.
        const uint foreign = 0xfffffffe;
        var range = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1);
        var enter = new ImageMemoryBarrier(StructureType.ImageMemoryBarrier, dstAccessMask: AccessFlags.TransferWriteBit,
            oldLayout: Copies == 0 ? ImageLayout.Undefined : ImageLayout.General, newLayout: ImageLayout.TransferDstOptimal,
            srcQueueFamilyIndex: foreign, dstQueueFamilyIndex: family, image: target, subresourceRange: range);
        vk.CmdPipelineBarrier(cmd, PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.TransferBit,
            0, 0, null, 0, null, 1, &enter);
        var layers = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, 0, 1);
        var offset = new Offset3D(Region.X, Region.Y, 0);
        var copy = new ImageCopy(srcSubresource: layers, dstSubresource: layers,
            srcOffset: offset, dstOffset: offset, extent: new((uint)Region.Width, (uint)Region.Height, 1));
        vk.CmdCopyImage(cmd, source, ImageLayout.TransferSrcOptimal, target, ImageLayout.TransferDstOptimal, 1, &copy);
        var leave = new ImageMemoryBarrier(StructureType.ImageMemoryBarrier, srcAccessMask: AccessFlags.TransferWriteBit,
            oldLayout: ImageLayout.TransferDstOptimal, newLayout: ImageLayout.General,
            srcQueueFamilyIndex: family, dstQueueFamilyIndex: foreign, image: target, subresourceRange: range);
        vk.CmdPipelineBarrier(cmd, PipelineStageFlags.TransferBit, PipelineStageFlags.BottomOfPipeBit,
            0, 0, null, 0, null, 1, &leave);
    }

    protected override void Detach()
    {
        if (target.Handle != 0) api!.DestroyImage(owner, target, null);
        if (memory.Handle != 0) api!.FreeMemory(owner, memory, null);
    }
}
#endif
