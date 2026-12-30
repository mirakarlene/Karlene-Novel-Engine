// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using KNE.Graphics.Abstractions;
using KNE.Rendering;
using KNE.Graphics.Backends;
using KNE.Graphics.Sdl;
using KNE.Graphics.OpenGL;
using KNE.Graphics.Vulkan;

namespace KNE.Graphics.Output;

// One native window owns one current set of GPU resources. The scene and
// session remain with the host across device loss and API replacement.
public class SceneWindow : IFrameOutput
{
    private SdlWindow window = null!;
    private readonly OutputDiagnostics? plan;
    private ISceneOutput? gpu;
    private SkiaLayer? layer;
    private bool closed, submitted;
    private readonly ITextPainter typography;
    private readonly bool vSync;
    private readonly bool matchDesktopWhite;
    private IReadOnlyDictionary<Asset,EffectKernel>? kernels;
    internal int Labels { get; private set; }
    internal Action<SceneWindow>? Closed { private get; set; }
    internal SkiaLayer Layer => layer!;
    internal SdlWindow Handle => window;
    internal ISceneOutput Device => gpu!;
    public DrawingFrame? Presented { get; private set; }
    public nint NativeHandle => window.Hwnd;
    public WindowEvents Observe(Action wake) => new(window, wake);
    public void Show() => window.Reveal();
    public void Hide() => window.Hide();
    public void Fullscreen(bool enabled) => window.Fullscreen(enabled);
    public (int Width, int Height) AvailableClientSize => window.AvailableClientSize();
    public void CenterInWorkArea(int width, int height) => window.Center(window.WorkArea(), width, height);
    public void InputArea(int x, int y, int width, int height) => window.InputArea(x, y, width, height);
    public void Sync() => window.Sync();
    public void TextInput(bool enabled) => window.TextInput(enabled);
    public OutputMode Api { get; }
    public GameViewport View { get; private set; }
    public bool RefreshPending => gpu?.RefreshPending == true;

    internal SceneWindow(OutputMode api, string title, ITextPainter typography, ShaderPair programs,
        IReadOnlyDictionary<Asset, Pixels> assets, int width, int height, OutputDiagnostics? plan = null,
        GpuSamples? timing = null, VulkanDeviceSlot? slot = null, bool hidden = false, DisplayArea? area = null,
        bool vSync = true, bool matchDesktopWhite = false)
    {
        Api = api;
        this.plan = plan;
        this.typography = typography;
        this.vSync = vSync;
        // Diagnostic readbacks of the swapchain expect an 8-bit target.
        this.matchDesktopWhite = matchDesktopWhite && plan == null && timing == null;
        bool vk = api == OutputMode.Vulkan;
        try
        {
            plan?.Step("loader");
            plan?.Step("window");
            window = new(title, vk, width, height, true, hidden: hidden);
            plan?.Log.Add("window");
            if (area.HasValue) window.Center(area.Value, width, height);
            View = Metrics();
            var size = Size(View);
            layer = new(typography, (_, _) => Labels++) { Faults = plan };
            // Keep the normal FIFO headroom. The lower-memory two-image
            // experiment showed long stalls and belongs to the probe only.
            var request = new SurfaceRequest(size.W, size.H, VSync: vSync, Validation: plan?.Validation == true, Readback: plan != null,
                PreferredImages: vk ? plan?.PreferredImages ?? 0u : 0u);
            gpu = vk ? CreateVulkan(request, slot, timing)
                : new GlOutput(window, request, plan, layer) { Timing = timing };
            gpu.Initialize(assets, programs);
        }
        catch (Exception ex)
        {
            plan?.Failed(ex);
            Dispose();
            // The input graph, snapshots and plugin descriptors have been
            // validated outside this factory. Do not retry application faults.
            if (ex is DllNotFoundException or EntryPointNotFoundException or SdlFailure or NotSupportedException)
                throw new OutputFault(plan?.Stage ?? "initialize", ex.Message, cause: ex);
            throw;
        }
    }

    private VulkanOutput CreateVulkan(SurfaceRequest request, VulkanDeviceSlot? slot = null, GpuSamples? timing = null)
    {
        // Only the final display pass converts the SDR canvas to linear scRGB.
        // Never change texture encoding, screenshots or the input to project effects.
        float white = matchDesktopWhite ? window.White : 1;
        if (white > 1 && float.IsFinite(white))
        {
            try { return new VulkanOutput(window, request with { White = white }, plan, layer, slot); }
            catch (NotSupportedException)
            {
                // Older drivers may lack the colorspace extension or the FP16
                // surface format. Retry SDR once before normal API fallback.
            }
        }
        return new VulkanOutput(window, request, plan, layer, slot) { Timing = timing };
    }

    internal static (int W, int H) Size(GameViewport view) =>
        ((int)Math.Round(view.Width * view.DpiX), (int)Math.Round(view.Height * view.DpiY));

    public GameViewport Metrics()
    {
        var (w, h) = window.Pixels();
        if (w == 0 || h == 0) return default;
        double scale = window.Scale;
        SdlVideo.Require(scale > 0, "scale");
        return new(w / scale, h / scale, scale, scale);
    }

    public virtual void Verify(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Submit without a session or a readback. A failed native present
        // is still eligible for fallback before the first game command.
        var (w, h) = Size(View);
        Rect full = new(0, 0, w, h);
        Present(new(default, new(0, 0, 1, 1), default, FramePlan.Compose([
            new(full, full, new Rectangle(0xff000000))
        ], ResourceTable.Empty)) { Width = w, Height = h });
    }

    // Re-submit the last confirmed picture on the owning video thread.
    // Readback is scoped to this request, never to the ordinary frame loop.
    public byte[] CaptureBgra(DrawingFrame frame)
    {
        if (Device.Capture != null || Size(Metrics()) != (frame.Width, frame.Height))
            throw new InvalidOperationException("Снимок недоступен во время изменения поверхности.");
        byte[]? pixels = null;
        Device.Capture = value => pixels = value;
        try { Present(frame); }
        finally { Device.Capture = null; }
        return pixels ?? throw new InvalidOperationException("Не удалось получить снимок.");
    }

    public byte[] DialogueThumbnail(DrawingFrame frame) => Layer.Thumbnail(frame);

    public void ReplaceImages(IReadOnlyList<SceneImage> images)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        UpdateImages(SceneDisplay.Prepare(images));
    }

    internal void UpdateImages(IReadOnlyDictionary<Asset,Pixels> images) =>
        gpu!.Replace(KNE.Graphics.Backends.DeviceResources.Describe(images),images,default);

    public void ReleaseTransition(long surface) => gpu?.ReleaseTransition(surface);

    public virtual void Present(DrawingFrame frame)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        // Publish before acquire, including on a fresh output after
        // recovery. Invalid project data never consumes a device retry.
        if (!ReferenceEquals(kernels,frame.Plan.Kernels))
        {
            layer!.Effects.Publish([..frame.Plan.Kernels.Values],Api==OutputMode.Vulkan,
                frame.Plan.Result.Format,()=>true);
            kernels = frame.Plan.Kernels;
        }
        Submit(frame);
    }

    internal virtual void Submit(DrawingFrame frame)
    {
        try { Device.Present(frame); }
        catch (NotSupportedException ex) when (ex.Message.StartsWith("Skia", StringComparison.Ordinal))
        {
            throw new OutputFault("text", ex.Message, cause: ex);
        }
        submitted = true;
        Presented = frame;
    }

    // Only the editor's canvas uses this path. Its scene contains the blank
    // descriptor alone. A game with textures must replay its own asset set.
    internal void ReplaceCanvasDevice(GameViewport view)
    {
        ObjectDisposedException.ThrowIf(closed,this);
        var (w,h)=Size(view);
        if (w<=0 || h<=0 || layer?.CanvasContent==null) throw new InvalidOperationException("No active canvas");
        var old=gpu;
        gpu=null;
        submitted=false;
        Presented=null;
        kernels=null;
        try
        {
            // Keep the native window, automation provider and input queue.
            // Never put a failed Vulkan device back into the idle slot.
            old?.Dispose();
            var previous=layer;
            layer=new(typography,(_,_)=>Labels++)
            {
                CanvasContent=previous.CanvasContent, CanvasCacheLimit=previous.CanvasCacheLimit, Faults=plan
            };
            previous.Dispose();
            var request=new SurfaceRequest(w,h,VSync:vSync,Validation:plan?.Validation==true,Readback:plan!=null);
            gpu=Api==OutputMode.Vulkan ? CreateVulkan(request) : new GlOutput(window,request,plan,layer);
            gpu.Initialize(SceneDisplay.Prepare(null),ScenePrograms.For(Api));
            View=view;
        }
        catch (Exception ex) when (ex is SdlFailure or NotSupportedException or DllNotFoundException or EntryPointNotFoundException)
        {
            throw new OutputFault("replace-canvas",ex.Message,cause:ex);
        }
    }

    public virtual void Rebuild(GameViewport view, OutputLoss loss)
    {
        var (w, h) = Size(view);
        if (w <= 0 || h <= 0) throw new InvalidOperationException("Zero allocation");
        try
        {
            // A replacement SDL window starts at the initial size. Apply
            // the owner's last physical extent before rebuilding its WSI.
            if (Size(Metrics()) != (w, h) && Size(Resize(w, h)) != (w, h))
                throw new OutputFault("extent", "Could not restore the last client size");
            gpu!.Rebuild(w, h, loss);
        }
        catch (OutputFault error) { plan?.Failed(error); throw; }
        catch (Exception ex) when (ex is SdlFailure or NotSupportedException)
        {
            var error = new OutputFault("rebuild", ex.Message, cause: ex);
            plan?.Failed(error);
            throw error;
        }
        View = view;
    }

    internal void SetModalParent(SceneWindow parent) => window.SetModalParent(parent.window);
    public void MinimumSize(int width, int height) => window.MinimumSize(width, height);
    public void FixedSize() => window.FixedSize();

    public GameViewport Resize(int width, int height)
    {
        window.Resize(width, height);
        return Metrics();
    }

    public GameViewport Restore()
    {
        window.Restore();
        return Metrics();
    }

    // Only the owner can opt in after a successful session. Recovery and
    // failed construction always use ordinary disposal.
    internal void ReuseOnClose()
    {
        if (!closed && submitted && gpu is VulkanOutput output) output.ReuseOnClose = true;
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        Presented = null;
        try { gpu?.Dispose(); }
        finally
        {
            try { layer?.Dispose(); }
            finally
            {
                if (window != null)
                {
                    window.Dispose();
                    plan?.Log.Remove("window");
                    window = null!;
                }
                plan?.Complete();
                Closed?.Invoke(this);
                Closed = null;
            }
        }
    }
}
