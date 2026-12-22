// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using Kne.GraphicsPrototype.Adapter;
using Kne.GraphicsPrototype.Drawing;
using SDL;
using static SDL.SDL3;

namespace Kne.GraphicsPrototype.WindowProbe;

internal sealed unsafe class RecoveryWindow : IFrameOutput
{
    private SDL_Window* window;
    private readonly FaultPlan plan;
    private ISceneOutput? gpu;
    private SkiaLayer? layer;
    private int labels;
    private readonly bool diagnostic;
    public OutputMode Api { get; }
    public GameViewport View { get; private set; }
    public bool RefreshPending => gpu is VulkanOutput { RefreshPending: true };
    internal byte[]? Pixels { get; private set; }
    internal DrawingFrame? Last { get; private set; }
    internal int Draws { get; private set; }
    internal SDL_Window* Handle => window;

    internal RecoveryWindow(OutputMode api, FaultPlan plan, SceneTypography typography, string shaders,
        IReadOnlyDictionary<Asset, Pixels> assets, int width, int height, bool diagnostic = true)
    {
        this.diagnostic = diagnostic;
        Api = api;
        this.plan = plan;
        bool vk = api == OutputMode.Vulkan;
        try
        {
            plan.Step("loader");
            if (!vk) SceneProbe.ConfigureGl();
            plan.Step("window");
            var flags = vk ? SDL_WindowFlags.SDL_WINDOW_VULKAN : SDL_WindowFlags.SDL_WINDOW_OPENGL;
            window = SDL_CreateWindow($"KNE recovery {api}", width, height, flags |
                SDL_WindowFlags.SDL_WINDOW_RESIZABLE | SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY);
            Program.Require(window != null, "window");
            plan.Log.Add("window");
            View = Metrics();
            var size = Size(View);
            layer = new(typography, (_, _) => labels++);
            if (vk)
            {
                var output = new VulkanOutput(window, (uint)size.W, (uint)size.H, true, plan.Validation, true, 1, plan) { Layer = layer };
                gpu = output;
                output.Initialize(assets, File.ReadAllBytes(Path.Combine(shaders, "vert.spv")),
                    File.ReadAllBytes(Path.Combine(shaders, "frag.spv")), true);
            }
            else
            {
                var output = new GlOutput(window, size.W, size.H, plan) { Layer = layer };
                gpu = output;
                output.Initialize(assets, true, false);
            }
            gpu.Capture = data => Pixels = data;
        }
        catch (Exception ex)
        {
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
        int w, h;
        Program.Require(SDL_GetWindowSizeInPixels(window, &w, &h), "pixels");
        if ((SDL_GetWindowFlags(window) & SDL_WindowFlags.SDL_WINDOW_MINIMIZED) != 0 || w == 0 || h == 0) return default;
        double scale = SDL_GetWindowDisplayScale(window);
        Program.Require(scale > 0, "scale");
        return new(w / scale, h / scale, scale, scale);
    }

    public void Verify(CancellationToken token)
    {
        plan.Step("control");
        token.ThrowIfCancellationRequested();
        // Exercise the real font bridge and a native present before any
        // session starts. Check both the ink and the clipped panel.
        Present(TypographySample.Create());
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
        // Only the readiness test requires pixels in a live window.
        if (!diagnostic) { gpu!.Capture = null; Pixels = null; }
    }

    public void Present(DrawingFrame frame)
    {
        Pixels = null;
        try { gpu!.Present(frame); }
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
            if (gpu is VulkanOutput vk) vk.Rebuild(window, (uint)w, (uint)h, loss);
            else ((GlOutput)gpu!).Rebuild(w, h);
        }
        catch (Exception ex) when (ex is SdlFailure or NotSupportedException)
        {
            throw new OutputFault("rebuild", ex.Message, cause: ex);
        }
        View = view;
        Console.WriteLine($"rebuild={Api} reason={loss} pixels={w}x{h} dpi={view.DpiX*96}");
    }

    internal GameViewport Resize(int width, int height)
    {
        bool ok = width == 0 ? SDL_MinimizeWindow(window) : SDL_SetWindowSize(window, width, height);
        Program.Require(ok && SDL_SyncWindow(window), "change window");
        SDL_PumpEvents();
        return Metrics();
    }

    internal GameViewport Restore()
    {
        Program.Require(SDL_RestoreWindow(window) && SDL_SyncWindow(window), "restore");
        SDL_PumpEvents();
        return Metrics();
    }

    public void Dispose()
    {
        if (window == null) return;
        try { gpu?.Dispose(); }
        finally
        {
            try { layer?.Dispose(); }
            finally
            {
                SDL_DestroyWindow(window);
                plan.Log.Remove("window");
                window = null;
            }
        }
    }
}
