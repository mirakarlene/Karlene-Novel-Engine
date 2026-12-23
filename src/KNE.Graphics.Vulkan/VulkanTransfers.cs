// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using Silk.NET.Vulkan;
using KNE.Graphics.Backends;

namespace KNE.Graphics.Vulkan;

internal unsafe sealed class VulkanTransfers(TransferTrace trace)
{
    // VkBuffer and VkImage are both non-dispatchable 64-bit handles on
    // win-x64. The layout argument changes position between the two APIs.
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void Upload(nint cmd, ulong src, ulong dst, ImageLayout layout, uint count, BufferImageCopy* regions);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void Download(nint cmd, ulong src, ImageLayout layout, ulong dst, uint count, BufferImageCopy* regions);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate Result Create(nint device, ImageCreateInfo* info, nint allocator, ulong* image);
    private readonly Dictionary<ulong, uint> formats = new();

    internal nint Vulkan(string name, nint address)
    {
        if (address == 0) return 0;
        if (name == "vkCreateImage")
        {
            var create = Marshal.GetDelegateForFunctionPointer<Create>(address);
            return trace.Keep(new Create((device, info, allocator, image) =>
            {
                var result = create(device, info, allocator, image);
                if (result == Result.Success)
                    formats[*image] = info->Format switch
                    {
                        Format.R8Unorm => 1, Format.R8G8B8A8Unorm or Format.B8G8R8A8Unorm => 4, _ => 0
                    };
                return result;
            }));
        }
        if (name == "vkCmdCopyBufferToImage")
        {
            var upload = Marshal.GetDelegateForFunctionPointer<Upload>(address);
            return trace.Keep(new Upload((cmd, src, dst, layout, count, regions) =>
            {
                for (uint i = 0; i < count; i++)
                    trace.Add(name, regions[i].ImageExtent.Width, regions[i].ImageExtent.Height, formats.GetValueOrDefault(dst));
                upload(cmd, src, dst, layout, count, regions);
            }));
        }
        if (name != "vkCmdCopyImageToBuffer") return address;
        var download = Marshal.GetDelegateForFunctionPointer<Download>(address);
        return trace.Keep(new Download((cmd, src, layout, dst, count, regions) =>
        {
            for (uint i = 0; i < count; i++)
                trace.Add(name, regions[i].ImageExtent.Width, regions[i].ImageExtent.Height, formats.GetValueOrDefault(src));
            download(cmd, src, layout, dst, count, regions);
        }));
    }

}
