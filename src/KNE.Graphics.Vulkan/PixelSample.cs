// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace KNE.Graphics.Vulkan;

// Optional one-pixel diagnostic, never part of presentation. Sample the first
// solid clear before present to distinguish image values from WGC observations.
internal unsafe sealed class PixelSample : IDisposable
{
    private readonly Vk vk;
    private readonly Device device;
    private Buffer buffer;
    private DeviceMemory memory;

    internal PixelSample(Vk vk, PhysicalDevice physical, Device device)
    {
        this.vk = vk;
        this.device = device;
        try
        {
            var info = new BufferCreateInfo
            {
                SType = StructureType.BufferCreateInfo, Size = 4, Usage = BufferUsageFlags.TransferDstBit
            };
            VulkanOutput.CheckResult(vk.CreateBuffer(device, &info, null, out buffer), "sample buffer");
            vk.GetBufferMemoryRequirements(device, buffer, out var requirements);
            vk.GetPhysicalDeviceMemoryProperties(physical, out var properties);
            const MemoryPropertyFlags flags = MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit;
            uint index = 0;
            while (index < properties.MemoryTypeCount && ((requirements.MemoryTypeBits & (1u << (int)index)) == 0 ||
                (properties.MemoryTypes[(int)index].PropertyFlags & flags) != flags)) index++;
            if (index == properties.MemoryTypeCount) throw new NotSupportedException("No coherent staging memory");
            var allocation = new MemoryAllocateInfo
            {
                SType = StructureType.MemoryAllocateInfo, AllocationSize = requirements.Size, MemoryTypeIndex = index
            };
            VulkanOutput.CheckResult(vk.AllocateMemory(device, &allocation, null, out memory), "sample memory");
            VulkanOutput.CheckResult(vk.BindBufferMemory(device, buffer, memory, 0), "bind sample");
        }
        catch { Dispose(); throw; }
    }

    internal void Record(CommandBuffer cmd, ImageMemoryBarrier before)
    {
        before.OldLayout = ImageLayout.TransferDstOptimal;
        before.NewLayout = ImageLayout.TransferSrcOptimal;
        before.SrcAccessMask = AccessFlags.TransferWriteBit;
        before.DstAccessMask = AccessFlags.TransferReadBit;
        vk.CmdPipelineBarrier(cmd, PipelineStageFlags.TransferBit, PipelineStageFlags.TransferBit,
            0, 0, null, 0, null, 1, &before);
        var copy = new BufferImageCopy
        {
            ImageSubresource = new(ImageAspectFlags.ColorBit, 0, 0, 1), ImageExtent = new(1, 1, 1)
        };
        vk.CmdCopyImageToBuffer(cmd, before.Image, ImageLayout.TransferSrcOptimal, buffer, 1, &copy);
        var host = new MemoryBarrier
        {
            SType = StructureType.MemoryBarrier, SrcAccessMask = AccessFlags.TransferWriteBit,
            DstAccessMask = AccessFlags.HostReadBit
        };
        vk.CmdPipelineBarrier(cmd, PipelineStageFlags.TransferBit, PipelineStageFlags.HostBit,
            0, 1, &host, 0, null, 0, null);
    }

    internal void ReadAfterFence()
    {
        void* data;
        VulkanOutput.CheckResult(vk.MapMemory(device, memory, 0, 4, 0, &data), "map sample");
        try
        {
            var pixel = (byte*)data;
            KNE.Graphics.Backends.OutputLog.Write?.Invoke($"before-present RGB={pixel[2]},{pixel[1]},{pixel[0]}");
        }
        finally { vk.UnmapMemory(device, memory); }
    }

    public void Dispose()
    {
        vk.DestroyBuffer(device, buffer, null);
        vk.FreeMemory(device, memory, null);
    }
}
