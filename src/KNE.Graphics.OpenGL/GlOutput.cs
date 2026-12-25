// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Silk.NET.OpenGL;

namespace KNE.Graphics.OpenGL;

internal unsafe sealed partial class GlOutput : IOutput
{
    private readonly IContextWindow window;
    private readonly GlDevice driver;
    private readonly OutputDiagnostics? plan;
    private readonly SurfaceRequest request;
    public DeviceResources Resources { get; }
    private GL gl => driver.Api;
    private bool sample, disposed;
    private int width, height;
    internal bool DenyFence { get; init; }
    public bool RefreshPending => false;
    public SurfaceInfo Info { get; private set; }

    internal GlOutput(IContextWindow window, SurfaceRequest request, OutputDiagnostics? plan = null, SkiaLayer? layer = null)
    {
        request.Validate();
        if (request.White != 1) throw new NotSupportedException("GL requires SDR");
        this.request = request;
        Resources = new(request.Limits);
        this.plan = plan;
        this.window = window;
        Layer = layer;
        width = request.Width;
        height = request.Height;
        sample = request.SampleColor;
        driver = new(window, plan);
        try
        {
            Sample("device");
            plan?.Step("format");
            var (r, g, b, a, samples, twice) = window.Format();
            KNE.Graphics.Backends.OutputLog.Write?.Invoke($"window rgba={r}/{g}/{b}/{a} msaaBuffers={(samples > 0 ? 1 : 0)}");
            if (Math.Min(r, Math.Min(g, b)) < 8 || samples != request.Samples || !twice)
                throw new NotSupportedException($"GL needs double buffered RGB8 with samples={request.Samples}");
            int requested = request.VSync ? 1 : 0;
            int interval = window.SetInterval(requested);
            if (interval != requested) throw new NotSupportedException("GL swap interval");
            Info = new(OutputMode.OpenGL, driver.Adapter, width, height, $"RGBA{r}/{g}/{b}/{a}", 2,
                samples, $"interval={interval}", request.Scene ? "RGBA8" : "none", request.Scene ? pending.Length : 0);
            Sample("chain");
        }
        catch { driver.Dispose(); throw; }
    }

    private void Sample(string point) => request.Sample?.Invoke(point, null);

    private void Current()
    {
        if (driver.Bind()) return;
        lost = true;
        context2D?.AbandonContext(false);
        throw new OutputFault("make current", "GL context");
    }

    public void Show(bool red) => Clear(red, .25f);

    internal void Clear(bool red, float green)
    {
        Current();
        gl.Viewport(0, 0, (uint)width, (uint)height);
        gl.ClearColor(red ? 1f : 0f, green, red ? 0f : 1f, 1f);
        gl.Clear(ClearBufferMask.ColorBufferBit);
        if (sample)
        {
            byte* pixel = stackalloc byte[4];
            gl.ReadPixels(0, 0, 1, 1, Silk.NET.OpenGL.PixelFormat.Rgba, PixelType.UnsignedByte, pixel);
            KNE.Graphics.Backends.OutputLog.Write?.Invoke($"before-present RGB={pixel[0]},{pixel[1]},{pixel[2]}");
            sample = false;
        }
        if (gl.GetError() != GLEnum.NoError) throw new InvalidOperationException("GL clear");
        window.Swap();
    }

    public void TestSkia()
    {
        Current();
        GlProbe.Gl(width, height, window.Resolve);
        window.Swap();
    }

    private readonly int owner = Environment.CurrentManagedThreadId;
    public void Dispose()
    {
        if (disposed) return;
        if (Environment.CurrentManagedThreadId != owner) throw new InvalidOperationException("GL owner thread");
        disposed = true;
        try
        {
            // Bind may itself detect a lost context. Still retire borrowed
            // Skia wrappers and the diagnostic ledger before destroying it.
            try { if (!lost) Current(); }
            finally { ReleaseScene(); }
        }
        finally
        {
            driver.Dispose();
            Sample("retired");
        }
    }
}
