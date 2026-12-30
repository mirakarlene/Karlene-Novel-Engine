// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Silk.NET.Vulkan;
using KNE.Graphics.Abstractions;
using System.Diagnostics;
using Buffer = Silk.NET.Vulkan.Buffer;
using Image = Silk.NET.Vulkan.Image;
using Semaphore = Silk.NET.Vulkan.Semaphore;

namespace KNE.Graphics.Vulkan;

internal interface IVulkanTarget
{
    void Record(Vk vk, PhysicalDevice physical, Device device, uint family, CommandBuffer cmd, Image source, Extent2D extent);
}

internal unsafe sealed partial class VulkanOutput : ISceneOutput
{
    private sealed class Slot
    {
        public QueryPool Timestamps;
        public PassTrace? Trace;
        public long Sample;
        public CommandPool Pool;
        public CommandBuffer Cmd, Resume, Finish;
        public Slot? Filtered;
        public SkiaSharp.GRVkAlloc Allocation;
        public ImageUsageFlags Usage;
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
    internal SkiaLayer? Layer { get; init; }
    private VulkanSkia? bridge;
    private bool Intermediate => LinearOutput || Layer != null || request.ForceTarget;
    private bool LinearOutput => whiteLevel > 1;
    public (long Wait, long Acquire, long Submit, long Present) LastTicks { get; private set; }
    public Action<Draw, Projection>? TextCommand { get; init; }
    public Action<byte[]>? Capture { get; set; }

    private Semaphore Signal()
    {
        var info = new SemaphoreCreateInfo(StructureType.SemaphoreCreateInfo);
        Check(vk.CreateSemaphore(device, &info, null, out var signal), "semaphore");
        releases.Push(() => vk.DestroySemaphore(device, signal, null));
        return signal;
    }

    private bool controls;

    public void Initialize(IReadOnlyDictionary<Asset, Pixels> assets, ShaderPair shaders)
    {
        controls = shaders.Controls;
        CheckOwner();
        bool diagnostic = request.Readback;
        BindPrograms(shaders);
        Layout((uint)(DeviceResources.MaxTextures + 2*slots.Length));
        releases.Push(Resources.Dispose);
        Sample("modules");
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
            if (Timing != null) CreateTimer(slot);
            if (Layer != null)
                Check(vk.AllocateCommandBuffers(device, &allocation, out slot.Resume), "post-Skia commands");
        }
        plan?.Step("assets");
        LoadOpening(assets);
        Sample("upload");
        fallback = textures.Values.First().Descriptor;
        // Keep device resources, the upload and command pools below the
        // checkpoint. Only extent-dependent objects are retired at resize.
        deviceResources = releases.Count;
        CreateSignals();
        CreateTargets(diagnostic);
        KNE.Graphics.Backends.OutputLog.Write?.Invoke($"slots={slots.Length} uploads={textures.Count} intermediate={Intermediate} readback={diagnostic}");
    }

    private int deviceResources, chainResources;
    private Semaphore[] finishedByImage = [];

    private void CreateSignals()
    {
        finishedByImage = images.Select(_ => Signal()).ToArray();
        chainResources = releases.Count;
    }

    public bool RefreshPending { get; private set; }

    private void CreateTargets(bool diagnostic)
    {
        plan?.Step("targets");
        scenePass = programs.Scene;
        displayPass = LinearOutput ? programs.Display : scenePass;
        if (!request.DeferredProgram) EnsurePrograms();
        readback = diagnostic ? Host(4UL * extent.Width * extent.Height, BufferUsageFlags.TransferDstBit, releases) : default;
        foreach (var slot in slots)
        {
            slot.Ready = Signal();
            if (slot.Filtered != null) slot.Filtered.Intermediate = default;
            if (!Intermediate) continue;
            // Skia borrows this slot's own SDR image. It never needs a
            // swapchain image or an acquire/present semaphore.
            slot.Usage = ImageUsageFlags.ColorAttachmentBit | ImageUsageFlags.SampledBit |
                (diagnostic ? ImageUsageFlags.TransferSrcBit : 0);
            if (Layer != null)
            {
                slot.Usage |= ImageUsageFlags.TransferSrcBit | ImageUsageFlags.TransferDstBit;
            }
            var attachment = Resources.Rent(new(extent.Width, extent.Height, (uint)Sdr, (uint)slot.Usage),
                () => AttachmentFor(slot.Usage));
            slot.Intermediate = attachment.Image;
            slot.Allocation = attachment.Allocation;
            var view = View(slot.Intermediate, Sdr);
            slot.Scene = Frame(scenePass, view);
            slot.Source = Bind(view, slot.Source);
        }
        outputs = images.Select((image, i) => new OutputImage(
            Frame(displayPass, View(image, LinearOutput ? Linear : Sdr)), finishedByImage[i])).ToArray();
        Sample("targets");
        if (Layer != null && request.DeferredText != true) EnsureText();
    }

    // Only frames that actually draw above a filter need a second SDR
    // target. Descriptor slots survive resize, borrowed views do not.
    private Slot FilteredTarget(Slot slot)
    {
        var target = slot.Filtered ??= new();
        if (target.Intermediate.Handle != 0) return target;
        if (slot.Finish.Handle == 0)
        {
            var info = new CommandBufferAllocateInfo(StructureType.CommandBufferAllocateInfo,
                commandPool:slot.Pool, commandBufferCount:1);
            Check(vk.AllocateCommandBuffers(device,&info,out slot.Finish),"overlay commands");
        }
        var attachment = Resources.Rent(new(extent.Width,extent.Height,(uint)Sdr,(uint)slot.Usage),
            () => AttachmentFor(slot.Usage));
        var view = View(attachment.Image,Sdr);
        target.Scene = Frame(scenePass,view);
        target.Source = Bind(view,target.Source);
        target.Allocation = attachment.Allocation;
        target.Usage = slot.Usage;
        target.Intermediate = attachment.Image;
        return target;
    }

    private CommandBuffer PaintLayer(Slot target,int index,CommandBuffer cmd,CommandBuffer resume,
        DrawingFrame frame,int start,int end)
    {
        // Skia submits on our graphics queue. The final fence covers every
        // earlier submission, including a second handoff after a filter.
        Barrier(cmd,target.Intermediate,ImageLayout.ColorAttachmentOptimal,ImageLayout.ColorAttachmentOptimal,
            AccessFlags.ColorAttachmentWriteBit,AccessFlags.ColorAttachmentReadBit | AccessFlags.ColorAttachmentWriteBit,
            PipelineStageFlags.ColorAttachmentOutputBit,PipelineStageFlags.ColorAttachmentOutputBit);
        Check(vk.EndCommandBuffer(cmd),"end native drawing");
        var draw = new SubmitInfo(StructureType.SubmitInfo,commandBufferCount:1,pCommandBuffers:&cmd);
        Check(vk.QueueSubmit(queue,1,&draw,default),"submit native drawing");
        try { bridge!.Draw(index,target,frame,start,end); }
        catch
        {
            // No slot fence will be submitted for this failed frame. Drain
            // that queue before resetting its pool. No swap image is held yet.
            if (!deviceLost) Check(vk.QueueWaitIdle(queue),"retire failed drawing");
            throw;
        }
        var begin = new CommandBufferBeginInfo(StructureType.CommandBufferBeginInfo,flags:CommandBufferUsageFlags.OneTimeSubmitBit);
        Check(vk.BeginCommandBuffer(resume,&begin),"resume after Skia");
        return resume;
    }

    private void EnsureText()
    {
        if (bridge != null) return;
        plan?.Step("text");
        bridge = new VulkanSkia(this);
        Sample("skia");
    }

    private void ReleaseScene()
    {
        bridge?.Dispose();
        while (releases.TryPop(out var release)) release();
#if KNE_CHURN_PROBE
        FinishAllocationProbe();
#endif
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
        // A retained pipeline can serve a different drawable after reopen
        // or resize. Like the scissor, the viewport belongs to this frame.
        var viewport = new Viewport(0, 0, extent.Width, extent.Height, 0, 1);
        vk.CmdSetViewport(cmd, 0, 1, &viewport);
    }

    private void Quad(CommandBuffer cmd, QuadParams data, DescriptorSet texture, Rect2D clip)
    {
        data.Viewport = new(extent.Width, extent.Height);
        vk.CmdSetScissor(cmd, 0, 1, &clip);
        vk.CmdBindDescriptorSets(cmd, PipelineBindPoint.Graphics, layout, 0, 1, &texture, 0, null);
        if (Timing != null) Timing.Trace.Parameters += sizeof(QuadParams);
        vk.CmdPushConstants(cmd, layout, Stages, 0, (uint)sizeof(QuadParams), &data);
        vk.CmdDraw(cmd, 4, 1, 0, 0);
    }

    private void PaintScene(CommandBuffer cmd, DrawingFrame frame, int count)
    {
        foreach (var draw in frame.Commands.AsSpan(0, count))
        {
            if (!SceneQuad.Project(draw, frame.Projection, extent.Width, extent.Height, TextCommand, out var quad)) continue;
            Quad(cmd, quad.Data, quad.Texture is { } asset ? textures[asset].Descriptor : fallback,
                new(new(quad.X, quad.Y), new((uint)quad.Width, (uint)quad.Height)));
        }
    }

    // Exercise the same result mapping as native failures. An injected loss
    // must still drain the healthy test device before releasing its buffers.
    private void CheckStage(string name)
    {
        if (plan == null) return;
        plan.Step(name);
        switch (plan.Loss(name))
        {
            case OutputLoss.Device: CheckResult(Result.ErrorDeviceLost, name); break;
            case OutputLoss.Outdated: CheckResult(Result.ErrorOutOfDateKhr, name); break;
            case OutputLoss.Surface: CheckResult(Result.ErrorSurfaceLostKhr, name); break;
        }
    }

    private uint Acquire(Slot slot)
    {
        uint index;
        CheckStage("acquire");
        var result = swap!.AcquireNextImage(device, chain, Timeout, slot.Ready, default, &index);
        if (result == Result.SuboptimalKhr) RefreshPending |= !ExpectedCrop();
        else if (result == Result.Success && plan?.Refresh("acquire") == true)
            RefreshPending = true;
        else Check(result, "acquire");
        return index;
    }

    public void Present(DrawingFrame frame)
    {
        CheckOwner();
        Resources.BeginFrame(frame);
        Resources.Validate(frame.Plan);
        float effect = ControlPass.Mode(frame, controls, out int end, Layer, true);
        bool overlay = end+1 < frame.Commands.Length;
        if (overlay && Layer == null) throw new NotSupportedException("Filtered UI needs Skia");
        int split = Layer?.Split(frame,end) ?? end;
        // Instantiate before acquiring an image so failed bootstrap cannot
        // strand a semaphore or an in-progress command buffer.
        EnsurePrograms();
        if (split < end || frame.Transition != null || overlay) EnsureText();
        var slot = slots[next];
        long begin = Stopwatch.GetTimestamp();
        Wait(slot);
        if (Timing != null) ReadTimer(slot);
        long waited = Stopwatch.GetTimestamp();
        // Only direct output requires a swap image while drawing. Defer
        // acquisition for Skia so an exception cannot strand a WSI semaphore.
        bool late = split < end || frame.Transition != null || overlay || plan is IVulkanTarget;
        var target = overlay ? FilteredTarget(slot) : slot;
        uint index = late ? 0 : Acquire(slot);
        long acquiredAt = Stopwatch.GetTimestamp();
        Begin(slot);
        var cmd = slot.Cmd;
        if (Timing != null)
        {
            active = slot.Trace;
            active?.Reset();
            vk.CmdResetQueryPool(cmd, slot.Timestamps, 0, active == null ? 2u : Capacity);
            vk.CmdWriteTimestamp(cmd, PipelineStageFlags.TopOfPipeBit, slot.Timestamps, 0);
        }
        StartPass(cmd, scenePass, Intermediate ? slot.Scene : outputs[index].Target);
        var input = ControlPass.Input(frame,effect,Timing);
        PaintScene(cmd, input, split);
        vk.CmdEndRenderPass(cmd);
        active?.Mark(cmd, Part.Native);

        if (split < end || frame.Transition != null) cmd = PaintLayer(slot,next,cmd,slot.Resume,input,split,end);
        if (overlay)
        {
            Barrier(cmd,slot.Intermediate,ImageLayout.ColorAttachmentOptimal,ImageLayout.ShaderReadOnlyOptimal,
                AccessFlags.ColorAttachmentWriteBit,AccessFlags.ShaderReadBit,
                PipelineStageFlags.ColorAttachmentOutputBit,PipelineStageFlags.FragmentShaderBit);
            StartPass(cmd,scenePass,target.Scene);
            Quad(cmd,new QuadParams { Bounds=new(0,0,extent.Width,extent.Height),
                Fill=new((float)frame.Time.TotalSeconds,Timing?.RasterHeight ?? (int)extent.Height,0,0),
                Stroke=ControlPass.Stage(frame),Style=new(0,0,effect,1) },slot.Source,new(default,extent));
            vk.CmdEndRenderPass(cmd);
            cmd = PaintLayer(target,next+slots.Length,cmd,slot.Finish,frame,end+1,frame.Commands.Length);
            effect = 0;
        }
        if (plan is IVulkanTarget external)
        {
            // Do not acquire or present the hidden bootstrap swapchain. The
            // experiment measures a synchronous handoff to another compositor.
            if (!Intermediate || effect != 0 || overlay || Timing != null || Capture != null)
                throw new NotSupportedException("Expected a complete SDR scene for the embedding probe.");
            Barrier(cmd, target.Intermediate, ImageLayout.ColorAttachmentOptimal, ImageLayout.TransferSrcOptimal,
                AccessFlags.ColorAttachmentWriteBit, AccessFlags.TransferReadBit,
                PipelineStageFlags.ColorAttachmentOutputBit, PipelineStageFlags.TransferBit);
            external.Record(vk, physical, device, family, cmd, target.Intermediate, extent);
            Check(vk.EndCommandBuffer(cmd), "end external copy");
            var copy = new SubmitInfo(StructureType.SubmitInfo, commandBufferCount: 1, pCommandBuffers: &cmd);
            Check(vk.ResetFences(device, 1, in slot.Done), "reset external fence");
            Check(vk.QueueSubmit(queue, 1, &copy, slot.Done), "submit external copy");
            Wait(slot);
            next = (next + 1) % slots.Length;
            return;
        }
        if (late)
        {
            var before = Stopwatch.GetTimestamp();
            try { index = Acquire(slot); }
            catch
            {
                if (!deviceLost) Check(vk.QueueWaitIdle(queue),"retire unpresented frame");
                throw;
            }
            acquiredAt += Stopwatch.GetTimestamp()-before;
        }
        var output = outputs[index];
        var scene = Intermediate ? target.Intermediate : images[index];
        // In the effects check capture the final SDR swap image. The
        // live FP16 route never requests a transfer from the swapchain.
        bool finalCapture = (Timing != null || plan != null) && Capture != null;
        if (finalCapture && LinearOutput) throw new InvalidOperationException("Expected SDR verification");
        var capture = finalCapture ? null : Capture;
        if (capture != null) RecordCapture(cmd, scene);
        Barrier(cmd, scene, capture == null ? ImageLayout.ColorAttachmentOptimal : ImageLayout.TransferSrcOptimal,
            Intermediate ? ImageLayout.ShaderReadOnlyOptimal : ImageLayout.PresentSrcKhr,
            capture == null ? AccessFlags.ColorAttachmentWriteBit : AccessFlags.TransferReadBit,
            Intermediate ? AccessFlags.ShaderReadBit : 0,
            capture == null ? PipelineStageFlags.ColorAttachmentOutputBit : PipelineStageFlags.TransferBit,
            Intermediate ? PipelineStageFlags.FragmentShaderBit : PipelineStageFlags.BottomOfPipeBit);
        if (Intermediate)
        {
            active?.Mark(cmd, Part.Final);
            StartPass(cmd, displayPass, output.Target);
            Quad(cmd, new QuadParams { Bounds = new(0, 0, extent.Width, extent.Height), Fill = new((float)frame.Time.TotalSeconds, Timing?.RasterHeight ?? (int)extent.Height, 0, 0), Stroke = ControlPass.Stage(frame),
                Style = new(0, 0, effect != 0 ? effect : LinearOutput ? 2 : 1, whiteLevel) },
                target.Source, new(default, extent));
            vk.CmdEndRenderPass(cmd);
            if (finalCapture)
            {
                RecordCapture(cmd, images[index]);
                capture = Capture;
            }
            Barrier(cmd, images[index], finalCapture ? ImageLayout.TransferSrcOptimal : ImageLayout.ColorAttachmentOptimal,
                ImageLayout.PresentSrcKhr, finalCapture ? AccessFlags.TransferReadBit : AccessFlags.ColorAttachmentWriteBit,
                0, finalCapture ? PipelineStageFlags.TransferBit : PipelineStageFlags.ColorAttachmentOutputBit,
                PipelineStageFlags.BottomOfPipeBit);
        }
        if (Timing != null) vk.CmdWriteTimestamp(cmd, PipelineStageFlags.BottomOfPipeBit, slot.Timestamps, 1);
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
        if (Timing != null)
        {
            slot.Sample = frame.Id.Frame;
            active = null;
        }
        long submitted = Stopwatch.GetTimestamp();
        if (Timing != null) Timing.Submitted = submitted;
        var current = chain;
        var present = new PresentInfoKHR(StructureType.PresentInfoKhr, waitSemaphoreCount: 1, pWaitSemaphores: &finished,
            swapchainCount: 1, pSwapchains: &current, pImageIndices: &index);
        CheckStage("submitted");
        // Timestamp the actual WSI call only when tracing. A return from
        // QueuePresent does not give the compositor's display time.
        bool trace = PresentationEvents.Log.IsEnabled();
        PresentTiming.Packet packet = default;
        if (feedback != null) feedback.Prepare(&packet, &present);
        long entering = trace ? Stopwatch.GetTimestamp() : 0;
        var status = swap!.QueuePresent(presentation, &present);
        long returned = trace ? Stopwatch.GetTimestamp() : 0;
        if (status == Result.SuboptimalKhr) RefreshPending |= !ExpectedCrop();
        else if (status == Result.Success && plan?.Refresh("present") == true)
            RefreshPending = true;
        else Check(status, "scene present");
        CheckStage("present");
        LastTicks = (waited - begin, acquiredAt - waited, submitted - acquiredAt, Stopwatch.GetTimestamp() - submitted);
        feedback?.Observe(packet.Id, frame.Id.Frame, entering);
        if (trace)
            PresentationEvents.Log.Present(frame.Id.Frame, frame.Id.Publication, begin, waited - begin,
                acquiredAt - waited, submitted, entering, returned, (int)index, Info.Images);
        next = (next + 1) % slots.Length;
        if (capture != null)
        {
            Wait(slot);
            int size = checked((int)(4 * extent.Width * extent.Height));
            void* p;
            Check(vk.MapMemory(device, readback.Memory, 0, (ulong)size, 0, &p), "map diagnostic");
            try
            {
                var pixels = plan == null ? new byte[size] : CaptureBuffer.Size(ref plan.Buffer.Frame, size);
                new ReadOnlySpan<byte>(p, size).CopyTo(pixels);
                capture(pixels);
            }
            finally { vk.UnmapMemory(device, readback.Memory); }
        }
    }

    private void RecordCapture(CommandBuffer cmd, Image scene)
    {
        // The Skia target already permits transfer. Allocate host memory on
        // the first player screenshot only and retire it with this extent.
        if (readback.Buffer.Handle == 0)
        {
            if (Layer == null || plan != null || Timing != null)
                throw new InvalidOperationException("Diagnostic capture disabled");
            readback = Host(4UL * extent.Width * extent.Height, BufferUsageFlags.TransferDstBit, releases);
        }
        Barrier(cmd, scene, ImageLayout.ColorAttachmentOptimal, ImageLayout.TransferSrcOptimal,
            AccessFlags.ColorAttachmentWriteBit, AccessFlags.TransferReadBit, PipelineStageFlags.ColorAttachmentOutputBit,
            PipelineStageFlags.TransferBit);
        var copy = new BufferImageCopy(imageSubresource: new(ImageAspectFlags.ColorBit, 0, 0, 1),
            imageExtent: new(extent.Width, extent.Height, 1));
        if (Timing != null) Timing.Trace.Captures++;
        vk.CmdCopyImageToBuffer(cmd, scene, ImageLayout.TransferSrcOptimal, readback.Buffer, 1, &copy);
        var host = new MemoryBarrier(StructureType.MemoryBarrier, srcAccessMask: AccessFlags.TransferWriteBit,
            dstAccessMask: AccessFlags.HostReadBit);
        vk.CmdPipelineBarrier(cmd, PipelineStageFlags.TransferBit, PipelineStageFlags.HostBit, 0, 1, &host, 0, null, 0, null);
    }
}
