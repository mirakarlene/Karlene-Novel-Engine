// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace KNE.Graphics.Vulkan;

internal unsafe sealed partial class VulkanOutput
{
    private const uint Capacity = 128;
    private PassTrace? active;
    private enum Part { Native, Skia, Shader, End, Final }

    // One trace per in-flight slot. The callback path must not allocate,
    // submit work or throw into Ganesh. Reject overflow after the fence.
    private sealed class PassTrace(Vk api, QueryPool pool)
    {
        private readonly Part[] parts = new Part[Capacity];
        internal uint Count;
        internal int Barriers, SkiaBarriers, Copies, Submits;
        private bool overflow, filter;
        private Action<bool>? onFilter;
        internal Action<bool> Filter => onFilter ??= SetFilter;
        private void SetFilter(bool value) => filter = value;
        internal void Reset()
        {
            Count = 2;
            Barriers = SkiaBarriers = Copies = Submits = 0;
            overflow = filter = false;
        }

        internal void Mark(CommandBuffer cmd, Part part)
        {
            if (Count >= Capacity) { overflow = true; return; }
            parts[Count] = filter && part == Part.Skia ? Part.Shader : part;
            api.CmdWriteTimestamp(cmd, PipelineStageFlags.BottomOfPipeBit, pool, Count++);
        }

        internal GpuPasses Resolve(double[] time)
        {
            if (overflow || Count < 4 || parts[2] != Part.Native || parts[Count-1] != Part.Final)
                throw new InvalidDataException("Expected intermediate Vulkan output and complete timestamp pairs");
            double skia = 0, shader = 0;
            int skiaPasses = 0, shaderPasses = 0;
            for (int i = 3; i < Count-1; i += 2)
            {
                if (parts[i+1] != Part.End || time[i+1] < time[i])
                    throw new InvalidDataException("Invalid Ganesh timestamp pair");
                double ms = time[i+1] - time[i];
                if (parts[i] == Part.Shader) { shader += ms; shaderPasses++; }
                else if (parts[i] == Part.Skia) { skia += ms; skiaPasses++; }
                else throw new InvalidDataException("Missing Ganesh render pass");
            }
            return new(time[2], skia, shader, time[1]-time[Count-1], skiaPasses, shaderPasses,
                Barriers, SkiaBarriers, Copies, Submits);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void BeginRender(CommandBuffer cmd, RenderPassBeginInfo* begin, SubpassContents contents);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void EndRender(CommandBuffer cmd);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate Result SubmitQueue(Queue target, uint count, SubmitInfo* info, Fence fence);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void CopyImage(CommandBuffer cmd, Image src, ImageLayout srcLayout, Image dst,
        ImageLayout dstLayout, uint count, ImageCopy* regions);

    // Wrap only the private resolver of the diagnostic Skia context. Use
    // the original dispatch pointer and keep each delegate rooted until
    // disposal. Bracket real commands, not the CPU's recording duration.
    private nint ProfileSkia(string name, nint address)
    {
        if (address == 0) return 0;
        var trace = Timing!.Trace;
        switch (name)
        {
            case "vkCmdBeginRenderPass":
                var begin = Marshal.GetDelegateForFunctionPointer<BeginRender>(address);
                return trace.Keep(new BeginRender((cmd, info, contents) =>
                {
                    active?.Mark(cmd, Part.Skia);
                    begin(cmd, info, contents);
                }));
            case "vkCmdEndRenderPass":
                var end = Marshal.GetDelegateForFunctionPointer<EndRender>(address);
                return trace.Keep(new EndRender(cmd =>
                {
                    end(cmd);
                    active?.Mark(cmd, Part.End);
                }));
            case "vkQueueSubmit":
                var submit = Marshal.GetDelegateForFunctionPointer<SubmitQueue>(address);
                return trace.Keep(new SubmitQueue((target, count, info, fence) =>
                {
                    if (active != null) active.Submits++;
                    return submit(target, count, info, fence);
                }));
            case "vkCmdCopyImage":
                var copy = Marshal.GetDelegateForFunctionPointer<CopyImage>(address);
                return trace.Keep(new CopyImage((cmd, src, from, dst, to, count, regions) =>
                {
                    if (active != null) active.Copies++;
                    copy(cmd, src, from, dst, to, count, regions);
                }));
            default: return address;
        }
    }
}
