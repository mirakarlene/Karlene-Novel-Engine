// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;

namespace KNE.Graphics.Backends;

// Historical captures keep their exact native reference path. Project
// kernels use a separate validated route, never a reference substitute.
internal static class ControlPass
{
    // The historical presenter draws at the requested DPI into a bitmap
    // whose dimensions are truncated independently, then stretches it back
    // over the stage. Account for the cropped fraction only in the filter
    // input. Its output viewport, scanline phase and overlay remain fixed.
    internal static DrawingFrame Input(DrawingFrame frame, float effect, GpuSamples? samples)
    {
        if (samples?.CaptureScale is not double scale) return frame;
        if (SkiaLayer.ProjectPass(frame))
            return frame with { Projection = frame.Projection with { SourceScale = scale } };
        if (effect == 0) return frame;
        static double Ratio(double length) => length / Math.Max(1, Math.Truncate(length));
        var p = frame.Projection;
        return frame with { Projection = p with
        {
            SourceScale = scale,
            ScaleX = p.ScaleX * Ratio(1280*scale),
            ScaleY = p.ScaleY * Ratio(720*scale)
        } };
    }

    internal static System.Numerics.Vector4 Stage(DrawingFrame frame)
    {
        var p = frame.Projection;
        return new((float)p.Left, (float)p.Top, (float)(1280 * p.ScaleX), (float)(720 * p.ScaleY));
    }

    internal static float Mode(DrawingFrame frame, bool enabled, out int end, SkiaLayer? layer = null, bool vulkan = false)
    {
        if (frame.Transition != null)
        {
            if (layer == null) throw new NotSupportedException("Transition needs a GPU Skia layer");
            end = frame.Commands.Length;
            return 0;
        }
        if (SkiaLayer.ProjectPass(frame))
        {
            if (layer == null) throw new NotSupportedException("Project shaders require a GPU Skia layer");
            layer.Effects.Validate(frame,vulkan);
            end = frame.Commands.Length;
            return 0;
        }
        // One control filter may be followed by unfiltered UI. Never skip
        // a second program or silently move it past an overlay.
        end = frame.Commands.Length;
        if (frame.Plan.Passes.Length == 1) return 0;
        foreach (var pass in frame.Plan.Passes)
        {
            if (frame.Commands[pass.First].Paint is not ApplyProgram) continue;
            if (end != frame.Commands.Length) throw new NotSupportedException("Multiple scene filters");
            end = pass.First;
        }
        if (end == frame.Commands.Length) return 0;
        var last = frame.Commands[end];
        var filter = (ApplyProgram)last.Paint;
        if (!enabled || filter.Source != "scene" || !filter.Textures.IsEmpty || !filter.Parameters.IsEmpty || filter.Program != new Asset("negative", 1) ||
            last.Bounds != new Rect(0, 0, 1280, 720) || last.Bounds != last.Clip)
            throw new NotSupportedException("Expected a full scene filter");
        return (filter.EntryPoint, filter.UsesTime) switch
        {
            ("invertScene", false) => 3,
            ("movingScene", true) => 4,
            _ => throw new NotSupportedException("Unknown filter")
        };
    }
}
