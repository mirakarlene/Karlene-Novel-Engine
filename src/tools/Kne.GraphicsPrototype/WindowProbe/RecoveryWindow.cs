// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using KNE.Graphics.Abstractions;
using Kne.GraphicsPrototype.Adapter;

namespace Kne.GraphicsPrototype.WindowProbe;

internal sealed class RecoveryWindow : IFrameOutput
{
    private SdlWindow window = null!;
    private readonly FaultPlan plan;
    private ISceneOutput? gpu;
    private SkiaLayer? layer;
    private int labels;
    private IReadOnlyDictionary<Asset,EffectKernel>? kernels;
    internal int Uploads => gpu!.Resources.Stats.Uploads;
    internal int Frozen => gpu!.Resources.Pictures.Frames.Count;
    private bool closed;
    private readonly bool diagnostic;
    public OutputMode Api { get; }
    public GameViewport View { get; private set; }
    public bool RefreshPending => gpu?.RefreshPending == true;
    internal byte[]? Pixels { get; private set; }
    internal DrawingFrame? Last { get; private set; }
    internal ISceneOutput Device => gpu!;
    internal long PrepareEnd { get; private set; }
    internal long CompileEnd { get; private set; }
    internal int Draws { get; private set; }
    internal Action<SkiaSharp.SKCanvas, long>? DiagnosticOverlay { set => layer!.DiagnosticOverlay = value; }
    internal SdlWindow Handle => window;
    internal Action<RecoveryWindow>? Verified { get; init; }

    internal RecoveryWindow(OutputMode api, FaultPlan plan, SceneTypography typography, string shaders,
        IReadOnlyDictionary<Asset, Pixels> assets, int width, int height, bool diagnostic = true, bool controls = true, GpuSamples? timing = null, VulkanDeviceSlot? slot = null)
    {
        this.diagnostic = diagnostic;
        Api = api;
        this.plan = plan;
        bool vk = api == OutputMode.Vulkan;
        try
        {
            plan.Step("loader");
            plan.Step("window");
            window = new($"KNE recovery {api}", vk, width, height, true);
            plan.Log.Add("window");
            View = Metrics();
            var size = Size(View);
            layer = new(typography, (_, _) => labels++) { Faults = plan };
            var request = new SurfaceRequest(size.W, size.H, Validation: plan.Validation, Readback: true);
            gpu = vk ? new VulkanOutput(window, request, plan, layer, slot) { Timing = timing }
                : new GlOutput(window, request, plan, layer) { Timing = timing };
            gpu.Initialize(assets, ControlShaders.For(vk ? shaders : null, controls));
            gpu.Capture = data => Pixels = data;
        }
        catch (Exception ex)
        {
            plan.Failed(ex);
            Dispose();
            // The input graph, snapshots and plugin descriptors have been
            // validated outside this factory. Do not retry application faults.
            if (ex is DllNotFoundException or EntryPointNotFoundException or SdlFailure or NotSupportedException)
                throw new OutputFault(plan.Stage, ex.Message, cause: ex);
            throw;
        }
    }

    private static (int W, int H) Size(GameViewport view) =>
        ((int)Math.Round(view.Width * view.DpiX), (int)Math.Round(view.Height * view.DpiY));

    internal GameViewport Metrics()
    {
        var (w, h) = window.Pixels();
        if (w == 0 || h == 0) return default;
        double scale = window.Scale;
        SdlVideo.Require(scale > 0, "scale");
        return new(w / scale, h / scale, scale, scale);
    }

    public void Verify(CancellationToken token)
    {
        try { VerifyOutput(token); }
        catch (OutputFault error) { plan.Failed(error); throw; }
    }

    private void VerifyOutput(CancellationToken token)
    {
        plan.Step("control");
        token.ThrowIfCancellationRequested();
        // Exercise the real font bridge and a native present before any
        // session starts. Check both the ink and the clipped panel.
        DrawFrame(TypographySample.Create());
        var (w, h) = Size(View);
        if (w < 800 || h < 450 || Pixels == null || labels == 0 ||
            Pixels[(368 * w + 765) * 4 + 2] != 255)
            throw new OutputFault("control", "Missing clipped panel");
        int bright = 0;
        for (int y = 65; y < 120; y++)
            for (int x = 80; x < 280; x++)
                if (Pixels[(y * w + x) * 4 + 2] > 170) bright++;
        if (bright < 100) throw new OutputFault("text", "No visible glyphs");
        plan.Step("ready");
        Verified?.Invoke(this);
        // Only the readiness test requires pixels in a live window.
        if (!diagnostic) { gpu!.Capture = null; Pixels = null; }
    }

    internal void UpdateImages(IReadOnlyDictionary<Asset,Pixels> images) =>
        gpu!.Replace(KNE.Graphics.Backends.DeviceResources.Describe(images),images,default);

    internal void CheckCompilation(EffectKernel kernel)
    {
        try
        {
            layer!.Effects.Publish([kernel with { Code = "broken" }],Api==OutputMode.Vulkan,default,()=>true);
            throw new InvalidOperationException("Bad SkSL accepted");
        }
        catch (InvalidDataException ex) when (ex.Message.Contains(kernel.Origin)) { }
    }

    public void ReleaseTransition(long surface) => gpu?.ReleaseTransition(surface);

    public void Present(DrawingFrame frame)
    {
        try
        {
            if (gpu!.Timing != null) PrepareEnd = System.Diagnostics.Stopwatch.GetTimestamp();
            // Publish before acquire, including on a fresh output after
            // recovery. Invalid project data never consumes a device retry.
            if (!ReferenceEquals(kernels,frame.Plan.Kernels))
            {
                layer!.Effects.Publish([..frame.Plan.Kernels.Values],Api==OutputMode.Vulkan,
                    frame.Plan.Result.Format,()=>true);
                kernels = frame.Plan.Kernels;
            }
            if (gpu.Timing != null) CompileEnd = System.Diagnostics.Stopwatch.GetTimestamp();
            DrawFrame(frame);
        }
        catch (OutputFault error) { plan.Failed(error); throw; }
    }

    private void DrawFrame(DrawingFrame frame)
    {
        Pixels = null;
        // Restoring a slot resets logical frame ids. Query slots need a
        // unique key even for the readiness check and across playbacks.
        if (gpu!.Timing is { } timing)
        {
            timing.Trace.Frame = Draws + 1;
            frame = frame with { Id = frame.Id with { Frame = Draws + 1 } };
        }
        try { gpu.Present(frame); }
        catch (NotSupportedException ex) when (ex.Message.StartsWith("Skia", StringComparison.Ordinal))
        {
            throw new OutputFault("text", ex.Message, cause: ex);
        }
        var (w, h) = Size(View);
        if (gpu.Capture != null && Pixels?.Length != w * h * 4) throw new InvalidDataException("Stale framebuffer dimensions");
        Last = frame;
        Draws++;
    }

    public void Rebuild(GameViewport view, OutputLoss loss)
    {
        var (w, h) = Size(view);
        if (w <= 0 || h <= 0) throw new InvalidOperationException("Zero allocation");
        try
        {
            // A replacement SDL window starts at the probe size. Apply
            // the owner's last physical extent before rebuilding its WSI.
            if (Size(Metrics()) != (w, h) && Size(Resize(w, h)) != (w, h))
                throw new OutputFault("extent", "Could not restore the last client size");
            gpu!.Rebuild(w, h, loss);
        }
        catch (OutputFault error) { plan.Failed(error); throw; }
        catch (Exception ex) when (ex is SdlFailure or NotSupportedException)
        {
            var error = new OutputFault("rebuild", ex.Message, cause: ex);
            plan.Failed(error);
            throw error;
        }
        View = view;
        Console.WriteLine($"rebuild={Api} reason={loss} pixels={w}x{h} dpi={view.DpiX*96}");
    }

    internal GameViewport Resize(int width, int height)
    {
        window.Resize(width, height);
        return Metrics();
    }

    internal GameViewport Restore()
    {
        window.Restore();
        return Metrics();
    }

    // Only the owner can opt in after a successful session. Recovery and
    // failed construction always use ordinary disposal, including simulated loss.
    internal void ReuseOnClose()
    {
        if (!closed && Last != null && gpu is VulkanOutput output) output.ReuseOnClose = true;
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        try { gpu?.Dispose(); }
        finally
        {
            try { layer?.Dispose(); }
            finally
            {
                if (window != null)
                {
                    window.Dispose();
                    plan.Log.Remove("window");
                    window = null!;
                }
                plan.Complete();
            }
        }
    }
}
