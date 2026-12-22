// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Silk.NET.Vulkan;
using Kne.GraphicsPrototype.Drawing;
using System.Diagnostics;
using System.Numerics;
using Buffer = Silk.NET.Vulkan.Buffer;
using Image = Silk.NET.Vulkan.Image;
using Semaphore = Silk.NET.Vulkan.Semaphore;

namespace Kne.GraphicsPrototype.WindowProbe;

internal unsafe sealed partial class VulkanOutput : IDrawingTarget
{
    private sealed class Slot
    {
        public CommandPool Pool;
        public CommandBuffer Cmd;
        public Fence Done;
        public Semaphore Ready;
        public Image Intermediate;
        public Framebuffer Scene;
        public DescriptorSet Source;
    }

    private readonly Slot[] slots = [new(), new()];
    private readonly record struct OutputImage(Framebuffer Target, Semaphore Finished);
    private OutputImage[] outputs = [];
    private Pass scenePass, displayPass;
    private float whiteLevel;
    private int next;
    private readonly int owner = Environment.CurrentManagedThreadId;
    private (Buffer Buffer, DeviceMemory Memory) readback;
    private DescriptorSet fallback;
    private const Format Sdr = Format.B8G8R8A8Unorm;
    private const Format Linear = Format.R16G16B16A16Sfloat;
    private const ulong Timeout = 5_000_000_000;
    private bool LinearOutput => whiteLevel > 1;
    internal (long Wait, long Acquire, long Submit, long Present) LastTicks { get; private set; }
    public Action<Draw, Projection>? TextCommand { get; init; }
    public Action<byte[]>? Capture { get; set; }

    private Semaphore Signal()
    {
        var info = new SemaphoreCreateInfo(StructureType.SemaphoreCreateInfo);
        Check(vk.CreateSemaphore(device, &info, null, out var signal), "semaphore");
        releases.Push(() => vk.DestroySemaphore(device, signal, null));
        return signal;
    }

    internal void Initialize(IReadOnlyDictionary<Asset, Pixels> assets, byte[] vert, byte[] frag, bool diagnostic)
    {
        Layout((uint)(assets.Count + slots.Length));
        var vs = Shader(vert);
        var fs = Shader(frag);
        scenePass = CreatePass(Sdr, vs, fs);
        displayPass = LinearOutput ? CreatePass(Linear, vs, fs) : scenePass;
        if (diagnostic) readback = Host(4UL * extent.Width * extent.Height, BufferUsageFlags.TransferDstBit, releases);
        foreach (var slot in slots)
        {
            var commands = new CommandPoolCreateInfo(StructureType.CommandPoolCreateInfo, queueFamilyIndex: family);
            Check(vk.CreateCommandPool(device, &commands, null, out slot.Pool), "frame pool");
            releases.Push(() => vk.DestroyCommandPool(device, slot.Pool, null));
            var allocation = new CommandBufferAllocateInfo(StructureType.CommandBufferAllocateInfo,
                commandPool: slot.Pool, commandBufferCount: 1);
            Check(vk.AllocateCommandBuffers(device, &allocation, out slot.Cmd), "frame commands");
            var fence = new FenceCreateInfo(StructureType.FenceCreateInfo, flags: FenceCreateFlags.SignaledBit);
            Check(vk.CreateFence(device, &fence, null, out slot.Done), "frame fence");
            releases.Push(() => vk.DestroyFence(device, slot.Done, null));
            slot.Ready = Signal();
            if (!LinearOutput) continue;
            // Blend in SDR before the display transform. The ordinary SDR
            // route draws straight into the acquired swapchain image.
            slot.Intermediate = CreateImage(extent, Sdr, ImageUsageFlags.ColorAttachmentBit |
                (diagnostic ? ImageUsageFlags.TransferSrcBit : 0));
            var view = View(slot.Intermediate, Sdr);
            slot.Scene = Frame(scenePass, view);
            slot.Source = Bind(view);
        }
        outputs = images.Select(image => new OutputImage(Frame(displayPass, View(image, LinearOutput ? Linear : Sdr)), Signal())).ToArray();
        Upload(assets);
        fallback = textures.Values.First();
        Console.WriteLine($"slots={slots.Length} uploads={textures.Count} intermediate={LinearOutput} readback={diagnostic}");
    }

    private void ReleaseScene()
    {
        while (releases.TryPop(out var release)) release();
    }

    private void Wait(Slot slot) => Check(vk.WaitForFences(device, 1, in slot.Done, true, Timeout), "frame fence");

    private void Begin(Slot slot)
    {
        Check(vk.ResetCommandPool(device, slot.Pool, 0), "reset commands");
        var start = new CommandBufferBeginInfo(StructureType.CommandBufferBeginInfo, flags: CommandBufferUsageFlags.OneTimeSubmitBit);
        Check(vk.BeginCommandBuffer(slot.Cmd, &start), "record");
    }

    private void StartPass(CommandBuffer cmd, Pass pass, Framebuffer frame)
    {
        var clear = new ClearValue { Color = new ClearColorValue(0f, 0f, 0f, 1f) };
        var start = new RenderPassBeginInfo(StructureType.RenderPassBeginInfo, renderPass: pass.Render,
            framebuffer: frame, renderArea: new(default, extent), clearValueCount: 1, pClearValues: &clear);
        vk.CmdBeginRenderPass(cmd, &start, SubpassContents.Inline);
        vk.CmdBindPipeline(cmd, PipelineBindPoint.Graphics, pass.Pipeline);
    }

    private struct Params
    {
        public Vector4 Bounds, Fill, Stroke, Style;
        public Vector2 Viewport;
    }

    private static Vector4 ColorOf(uint argb)
    {
        float a = (argb >> 24) / 255f;
        return new((argb >> 16 & 255) * a / 255, (argb >> 8 & 255) * a / 255, (argb & 255) * a / 255, a);
    }

    private void Quad(CommandBuffer cmd, Params data, DescriptorSet texture, Rect2D clip)
    {
        data.Viewport = new(extent.Width, extent.Height);
        vk.CmdSetScissor(cmd, 0, 1, &clip);
        vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Graphics, layout, 0, 1, &texture, 0, null);
        vk.CmdPushConstants(cmd, layout, Stages, 0, (uint)sizeof(Params), &data);
        vk.CmdDraw(cmd, 4, 1, 0, 0);
    }

    private void PaintScene(CommandBuffer cmd, DrawingFrame frame)
    {
        static int Edge(double x, uint max) => (int)Math.Clamp(Math.Ceiling(x - .5), 0, max);
        foreach (var draw in frame.Commands)
        {
            var p = frame.Projection;
            var bounds = p.Pixels(draw.Bounds);
            var clip = p.Pixels(draw.Clip);
            int x = Edge(clip.X, extent.Width), y = Edge(clip.Y, extent.Height);
            int w = Edge(clip.X + clip.Width, extent.Width) - x, h = Edge(clip.Y + clip.Height, extent.Height) - y;
            if (w <= 0 || h <= 0 || bounds.Width <= 0 || bounds.Height <= 0) continue;
            var data = new Params { Bounds = new((float)bounds.X, (float)bounds.Y, (float)bounds.Width, (float)bounds.Height) };
            var set = fallback;
            switch (draw.Paint)
            {
                case Rectangle r:
                    data.Fill = ColorOf(r.Argb);
                    data.Stroke = ColorOf(r.Stroke);
                    data.Style = new((float)(r.Radius * p.ScaleX), (float)(r.Thickness * p.ScaleX), 0, 0);
                    break;
                case Drawing.Image picture:
                    set = textures[picture.Texture];
                    data.Style.Z = 1;
                    break;
                case Text when TextCommand != null:
                    // 5.3 observes the exact insertion point without pretending to shape glyphs.
                    TextCommand(draw, p);
                    continue;
                default: throw new NotSupportedException(draw.Paint.GetType().Name);
            }
            Quad(cmd, data, set, new(new(x, y), new((uint)w, (uint)h)));
        }
    }

    public void Present(DrawingFrame frame)
    {
        if (owner != Environment.CurrentManagedThreadId) throw new InvalidOperationException("Vulkan owner thread");
        var slot = slots[next];
        long begin = Stopwatch.GetTimestamp();
        Wait(slot);
        long waited = Stopwatch.GetTimestamp();
        uint index;
        var result = swap!.AcquireNextImage(device, chain, Timeout, slot.Ready, default, &index);
        if (result != Result.SuboptimalKhr) Check(result, "acquire");
        long acquiredAt = Stopwatch.GetTimestamp();
        var output = outputs[index];
        Begin(slot);
        var cmd = slot.Cmd;
        StartPass(cmd, scenePass, LinearOutput ? slot.Scene : output.Target);
        PaintScene(cmd, frame);
        vk.CmdEndRenderPass(cmd);

        var scene = LinearOutput ? slot.Intermediate : images[index];
        var capture = Capture;
        if (capture != null) RecordCapture(cmd, scene);
        Barrier(cmd, scene, capture == null ? ImageLayout.ColorAttachmentOptimal : ImageLayout.TransferSrcOptimal,
            LinearOutput ? ImageLayout.ShaderReadOnlyOptimal : ImageLayout.PresentSrcKhr,
            capture == null ? AccessFlags.ColorAttachmentWriteBit : AccessFlags.TransferReadBit,
            LinearOutput ? AccessFlags.ShaderReadBit : 0,
            capture == null ? PipelineStageFlags.ColorAttachmentOutputBit : PipelineStageFlags.TransferBit,
            LinearOutput ? PipelineStageFlags.FragmentShaderBit : PipelineStageFlags.BottomOfPipeBit);
        if (LinearOutput)
        {
            StartPass(cmd, displayPass, output.Target);
            Quad(cmd, new Params { Bounds = new(0, 0, extent.Width, extent.Height), Style = new(0, 0, 2, whiteLevel) },
                slot.Source, new(default, extent));
            vk.CmdEndRenderPass(cmd);
            Barrier(cmd, images[index], ImageLayout.ColorAttachmentOptimal, ImageLayout.PresentSrcKhr,
                AccessFlags.ColorAttachmentWriteBit, 0, PipelineStageFlags.ColorAttachmentOutputBit, PipelineStageFlags.BottomOfPipeBit);
        }
        Check(vk.EndCommandBuffer(cmd), "end scene");

        // A submission fence protects the frame slot, not the presentation
        // engine. Reuse Finished only after reacquiring that particular image.
        var ready = slot.Ready;
        var finished = output.Finished;
        var stage = PipelineStageFlags.ColorAttachmentOutputBit;
        var submit = new SubmitInfo(StructureType.SubmitInfo, waitSemaphoreCount: 1, pWaitSemaphores: &ready,
            pWaitDstStageMask: &stage, commandBufferCount: 1, pCommandBuffers: &cmd, signalSemaphoreCount: 1,
            pSignalSemaphores: &finished);
        Check(vk.ResetFences(device, 1, in slot.Done), "reset submit fence");
        Check(vk.QueueSubmit(queue, 1, &submit, slot.Done), "scene submit");
        long submitted = Stopwatch.GetTimestamp();
        var current = chain;
        var present = new PresentInfoKHR(StructureType.PresentInfoKhr, waitSemaphoreCount: 1, pWaitSemaphores: &finished,
            swapchainCount: 1, pSwapchains: &current, pImageIndices: &index);
        Check(swap.QueuePresent(presentation, &present), "scene present");
        LastTicks = (waited - begin, acquiredAt - waited, submitted - acquiredAt, Stopwatch.GetTimestamp() - submitted);
        next = (next + 1) % slots.Length;
        if (capture != null)
        {
            Wait(slot);
            int size = checked((int)(4 * extent.Width * extent.Height));
            void* p;
            Check(vk.MapMemory(device, readback.Memory, 0, (ulong)size, 0, &p), "map diagnostic");
            try { capture(new ReadOnlySpan<byte>(p, size).ToArray()); }
            finally { vk.UnmapMemory(device, readback.Memory); }
        }
    }

    private void RecordCapture(CommandBuffer cmd, Image scene)
    {
        if (readback.Buffer.Handle == 0) throw new InvalidOperationException("Diagnostic capture disabled");
        Barrier(cmd, scene, ImageLayout.ColorAttachmentOptimal, ImageLayout.TransferSrcOptimal,
            AccessFlags.ColorAttachmentWriteBit, AccessFlags.TransferReadBit, PipelineStageFlags.ColorAttachmentOutputBit,
            PipelineStageFlags.TransferBit);
        var copy = new BufferImageCopy(imageSubresource: new(ImageAspectFlags.ColorBit, 0, 0, 1),
            imageExtent: new(extent.Width, extent.Height, 1));
        vk.CmdCopyImageToBuffer(cmd, scene, ImageLayout.TransferSrcOptimal, readback.Buffer, 1, &copy);
        var host = new MemoryBarrier(StructureType.MemoryBarrier, srcAccessMask: AccessFlags.TransferWriteBit,
            dstAccessMask: AccessFlags.HostReadBit);
        vk.CmdPipelineBarrier(cmd, PipelineStageFlags.TransferBit, PipelineStageFlags.HostBit, 0, 1, &host, 0, null, 0, null);
    }
}
