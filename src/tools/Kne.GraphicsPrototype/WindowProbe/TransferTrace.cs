// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace Kne.GraphicsPrototype.WindowProbe;

// Only the local Skia resolver sees these delegates. The original entry
// point is called exactly once. Keep delegates rooted through GRContext
// disposal and defer checks and file I/O until outside native callbacks.
internal unsafe sealed class TransferTrace
{
    private readonly List<Delegate> roots = [];
    private readonly List<(long Frame, string Api, uint Width, uint Height, uint Bytes)> copies = new(256);
    internal long Frame;
    internal int Captures;
    internal long Parameters;
    private bool suspect;

    private nint Keep(Delegate callback)
    {
        roots.Add(callback);
        return Marshal.GetFunctionPointerForDelegate(callback);
    }

    private void Add(string name, uint w, uint h, uint bytesPerPixel)
    {
        copies.Add((Frame, name, w, h, w * h * bytesPerPixel));
        suspect |= name is "glReadPixels" or "vkCmdCopyImageToBuffer" || (w >= 1280 && h >= 720);
    }

    // OpenGL core transfer functions in the pinned Skia backend. Unknown
    // formats retain the area and report zero known payload bytes.
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void Tex(uint target, int level, int a, int b, int c, int d, uint format, uint type, nint pixels);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void Read(int x, int y, int w, int h, uint format, uint type, nint pixels);

    internal nint Gl(string name, nint address)
    {
        if (address == 0) return 0;
        if (name == "glReadPixels")
        {
            var call = Marshal.GetDelegateForFunctionPointer<Read>(address);
            return Keep(new Read((x, y, w, h, format, type, data) =>
            {
                Add(name, (uint)w, (uint)h, 0);
                call(x, y, w, h, format, type, data);
            }));
        }
        if (name is not ("glTexSubImage2D" or "glTexImage2D")) return address;
        var tex = Marshal.GetDelegateForFunctionPointer<Tex>(address);
        return Keep(new Tex((target, level, a, b, c, d, format, type, data) =>
        {
            bool sub = name == "glTexSubImage2D";
            if (sub || data != 0)
                Add(name, (uint)(sub ? c : b), (uint)(sub ? d : c),
                    type != 0x1401 ? 0u : format switch { 0x1903 or 0x1906 => 1u, 0x1908 or 0x80e1 => 4u, _ => 0u });
            tex(target, level, a, b, c, d, format, type, data);
        }));
    }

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
            return Keep(new Create((device, info, allocator, image) =>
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
            return Keep(new Upload((cmd, src, dst, layout, count, regions) =>
            {
                for (uint i = 0; i < count; i++)
                    Add(name, regions[i].ImageExtent.Width, regions[i].ImageExtent.Height, formats.GetValueOrDefault(dst));
                upload(cmd, src, dst, layout, count, regions);
            }));
        }
        if (name != "vkCmdCopyImageToBuffer") return address;
        var download = Marshal.GetDelegateForFunctionPointer<Download>(address);
        return Keep(new Download((cmd, src, layout, dst, count, regions) =>
        {
            for (uint i = 0; i < count; i++)
                Add(name, regions[i].ImageExtent.Width, regions[i].ImageExtent.Height, formats.GetValueOrDefault(src));
            download(cmd, src, layout, dst, count, regions);
        }));
    }

    internal void Save(string folder, bool verify)
    {
        File.WriteAllLines(Path.Combine(folder, "skia.csv"), copies.Select(c =>
            $"{c.Frame},{c.Api},{c.Width},{c.Height},{c.Bytes}").Prepend("frame,api,width,height,knownBytes"));
        Console.WriteLine($"skiaCopies={copies.Count} hostReadbacks={Captures} parameterBytes={Parameters}");
        if (suspect || copies.Count == 0 || Captures != (verify ? 10 : 0))
            throw new InvalidDataException("Unexpected transfer trace");
    }
}
