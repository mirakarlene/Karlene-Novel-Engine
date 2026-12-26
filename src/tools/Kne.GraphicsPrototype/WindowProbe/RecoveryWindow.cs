// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using KNE.Graphics.Abstractions;
using KNE.Rendering;

namespace Kne.GraphicsPrototype.WindowProbe;

internal sealed class RecoveryWindow : SceneWindow
{
    private readonly FaultPlan plan;
    internal int Uploads => Device.Resources.Stats.Uploads;
    internal int Frozen => Device.Resources.Pictures.Frames.Count;
    private readonly bool diagnostic;
    internal byte[]? Pixels { get; private set; }
    internal DrawingFrame? Last { get; private set; }
    internal long PrepareEnd { get; private set; }
    internal long CompileEnd { get; private set; }
    internal int Draws { get; private set; }
    internal long FirstCompileTicks { get; private set; }
    internal Action<SkiaSharp.SKCanvas, long>? DiagnosticOverlay { set => Layer.DiagnosticOverlay = value; }
    internal Action<RecoveryWindow>? Verified { get; init; }

    internal RecoveryWindow(OutputMode api, FaultPlan plan, SceneTypography typography, string shaders,
        IReadOnlyDictionary<Asset, Pixels> assets, int width, int height, bool diagnostic = true, bool controls = true, GpuSamples? timing = null, VulkanDeviceSlot? slot = null)
        : base(api, $"KNE recovery {api}", typography, ControlShaders.For(api == OutputMode.Vulkan ? shaders : null, controls),
            assets, width, height, plan, timing, slot)
    {
        this.diagnostic = diagnostic;
        this.plan = plan;
        Device.Capture = data => Pixels = data;
        if (timing != null)
            Layer.Effects.OnCompile = ticks => { if (FirstCompileTicks == 0) FirstCompileTicks = ticks; };
    }

    public override void Verify(CancellationToken token)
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
        Submit(TypographySample.Create());
        var (w, h) = Size(View);
        if (w < 800 || h < 450 || Pixels == null || Labels == 0 ||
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
        if (!diagnostic) { Device.Capture = null; Pixels = null; }
    }

    internal void CheckCompilation(EffectKernel kernel)
    {
        try
        {
            Layer.Effects.Publish([kernel with { Code = "broken" }],Api==OutputMode.Vulkan,default,()=>true);
            throw new InvalidOperationException("Bad SkSL accepted");
        }
        catch (InvalidDataException ex) when (ex.Message.Contains(kernel.Origin)) { }
    }

    public override void Present(DrawingFrame frame)
    {
        if (Device.Timing != null) PrepareEnd = System.Diagnostics.Stopwatch.GetTimestamp();
        try { base.Present(frame); }
        catch (OutputFault error) { plan.Failed(error); throw; }
    }

    internal override void Submit(DrawingFrame frame)
    {
        if (Device.Timing != null) CompileEnd = System.Diagnostics.Stopwatch.GetTimestamp();
        Pixels = null;
        // Restoring a slot resets logical frame ids. Query slots need a
        // unique key even for the readiness check and across playbacks.
        if (Device.Timing is { } timing)
        {
            timing.Trace.Frame = Draws + 1;
            frame = frame with { Id = frame.Id with { Frame = Draws + 1 } };
        }
        base.Submit(frame);
        var (w, h) = Size(View);
        if (Device.Capture != null && Pixels?.Length != w * h * 4) throw new InvalidDataException("Stale framebuffer dimensions");
        Last = frame;
        Draws++;
    }

    public override void Rebuild(GameViewport view, OutputLoss loss)
    {
        base.Rebuild(view, loss);
        var (w,h) = Size(view);
        Console.WriteLine($"rebuild={Api} reason={loss} pixels={w}x{h} dpi={view.DpiX*96}");
    }
}
