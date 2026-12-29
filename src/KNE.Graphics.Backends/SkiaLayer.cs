// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using SkiaSharp;

namespace KNE.Graphics.Backends;

internal interface ITextPainter
{
    int Layouts { get; }
    void Draw(SKCanvas canvas, Rect bounds, Text text, SKPaint paint, double? sourceScale, double seconds);
}

// Native quads produce the background. Once a label or group is reached,
// subsequent sprites borrow already resident textures without reordering.
internal sealed partial class SkiaLayer(ITextPainter typography, Action<Draw, Projection> observe,
    Func<(int X,int Y)>? screenOrigin = null) : IDisposable
{
    private readonly SKPaint paint = new() { IsAntialias = true };
    private readonly PanelCoverage coverage = new();
    private readonly SKPaint alpha = new();
    private int submissions, primitives;
    internal Action<SKCanvas, long>? DiagnosticOverlay { get; set; }
    // The graph probe supplies vector content even on a frame containing
    // only a clear colour. Borrow the existing Skia pass on both APIs.
    internal long? CanvasCacheLimit { get; set; }
    internal bool PurgeCanvasCache { get; set; }
    internal Action<SKCanvas>? CanvasContent { get; set; }
    internal Action<bool>? TraceFilter { get; set; }
    internal OutputDiagnostics? Faults { get; init; }
    internal EffectLibrary Effects { get; } = new();

    public int Split(DrawingFrame frame, int end)
    {
        if (CanvasContent != null || frame.Transition != null || ProjectPass(frame)) return 0;
        int start = 0;
        for (int i=0;i<end;i++)
        {
            var draw = frame.Commands[i];
            if (draw.GroupOpacity != 1 || draw.Paint is Text) return start;
            if (draw.Paint is Image or Pattern) start = i+1;
        }
        return end;
    }

    public void Draw(GRContext context, SKSurface surface, DrawingFrame frame, int start, int end,
        Func<Asset,SKImage> image, DeviceResources resources)
    {
        if (context.IsAbandoned || surface.Context == null) throw new OutputFault("text", "GPU surface unavailable");
        var canvas = surface.Canvas;
        int original = canvas.SaveCount;
        canvas.Save();
        try
        {
            // Exercise failures while the surface is borrowed. Always run
            // the same restore/submit path as a real failed draw.
            Faults?.Step("borrow");
            var p = frame.Projection;
            canvas.Translate((float)p.Left, (float)p.Top);
            canvas.Scale((float)p.ScaleX, (float)p.ScaleY);
            if (frame.Transition != null) DrawTransition(context,canvas,frame,image,resources);
            else if (ProjectPass(frame)) DrawFiltered(context, canvas, frame, image, resources, Effects);
            else PaintRange(canvas, frame, start, end, image, p);
            if (CanvasContent != null)
            {
                // The GL context is current only inside the borrowed GPU pass.
                // Purge unlocked entries here, never from the settings callback.
                if (CanvasCacheLimit is {} budget && context.GetResourceCacheLimit()!=budget)
                    context.SetResourceCacheLimit(budget);
                if (PurgeCanvasCache)
                {
                    context.PurgeUnlockedResources(false);
                    PurgeCanvasCache=false;
                }
                canvas.ResetMatrix();
                CanvasContent(canvas);
            }
            if (DiagnosticOverlay != null)
            {
                // Instrument the composed output only. Never put a changing
                // frame id into the cached input of an animated filter.
                canvas.ResetMatrix();
                DiagnosticOverlay(canvas, frame.Id.Frame);
            }
        }
        finally
        {
            // Even a throwing host must relinquish the canvas and submit its
            // pending work before the owner can discard or reuse this target.
            canvas.RestoreToCount(original);
            surface.Flush(false, false);
            context.Submit(false);
        }
        if (context.IsAbandoned) throw new OutputFault("text", "Skia submission failed");
        submissions++;
    }

    // A-full has no textures or shader passes. Repaint its accepted commands
    // directly at slot resolution, without enabling readback on every frame.
    internal byte[] Thumbnail(DrawingFrame frame)
    {
        using var bitmap = new SKBitmap(320, 180);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Black);
        var p = new Projection(0, 0, .25, .25);
        canvas.Scale(.25f);
        PaintRange(canvas, frame, 0, frame.Commands.Length,
            _ => throw new NotSupportedException("Thumbnail requires scene images"), p);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    private void PaintRange(SKCanvas canvas, DrawingFrame frame, int start, int end,
        Func<Asset,SKImage> image, Projection p, bool projected = false)
    {
        int initial = canvas.SaveCount;
        void Isolate(double opacity)
        {
            alpha.Color = SKColors.White.WithAlpha((byte)Math.Round(opacity*255));
            canvas.SaveLayer(alpha);
        }
        canvas.Save();
        try
        {
            string? group = null;
            double opacity = 1;
            foreach (var draw in frame.Commands.AsSpan(start..end))
            {
                // Screen opacity is applied after compositing all children.
                // Applying it per rectangle leaks lower siblings into overlaps.
                if (group != draw.Layer || opacity != draw.GroupOpacity)
                {
                    if (opacity != 1) canvas.Restore();
                    (group, opacity) = (draw.Layer, draw.GroupOpacity);
                    if (opacity != 1) Isolate(opacity);
                }
                if (draw.Opacity == 0 || opacity == 0) continue;
                int parent = canvas.SaveCount;
                canvas.Save();
                try
                {
                    bool snapped = draw.Paint is Rectangle { SnapToPixels: true, Thickness: > 0 };
                    if (!snapped) canvas.ClipRect(Bounds(draw.Clip), SKClipOperation.Intersect, false);
                    switch (draw.Paint)
                    {
                        case Pattern pattern:
                            PatternFill(canvas, draw, pattern, p);
                            break;
                        case Rectangle panel:
                            if (draw.Opacity != 1)
                            {
                                if (panel.Thickness != 0) Isolate(draw.Opacity);
                                else panel = panel with { Argb = (panel.Argb & 0xFFFFFFu) |
                                    ((uint)Math.Round((panel.Argb >> 24)*draw.Opacity) << 24) };
                            }
                            Panel(canvas, Bounds(draw.Bounds), panel, snapped ? Bounds(draw.Clip) : null);
                            primitives++;
                            break;
                        case Image sprite:
                            var rect = Bounds(draw.Bounds);
                            if (sprite.Angle != 0) canvas.RotateDegrees((float)sprite.Angle,rect.MidX,rect.MidY);
                            alpha.Color = SKColors.White.WithAlpha((byte)Math.Round(draw.Opacity*255));
                            if (projected && sprite.Angle == 0)
                                ResolveProjection(canvas,image(sprite.Texture),rect,null,draw.Opacity);
                            else canvas.DrawImage(image(sprite.Texture),rect,new SKSamplingOptions(SKFilterMode.Linear),alpha);
                            break;
                        case Text label:
                            if (draw.Opacity != 1) Isolate(draw.Opacity);
                            typography.Draw(canvas, draw.Bounds, label, paint, p.SourceScale,
                                label.UseFrameTime ? frame.Time.TotalSeconds : label.Seconds);
                            observe(draw, p);
                            break;
                        default: throw new NotSupportedException(draw.Paint.GetType().Name);
                    }
                }
                finally { canvas.RestoreToCount(parent); }
            }
        }
        finally { canvas.RestoreToCount(initial); }
    }

    private static SKRect Bounds(Rect r) => SKRect.Create((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height);

    private static float Snap(float value) => MathF.Ceiling(MathF.Floor(value*16+.5f)*.5f)*.125f;

    private void Panel(SKCanvas canvas, SKRect bounds, Rectangle panel, SKRect? viewport)
    {
        paint.Style = SKPaintStyle.Fill;
        float radius = (float)panel.Radius, radiusY = radius;
        float thickness = (float)panel.Thickness;
        if (thickness > 0)
        {
            // WPF covers the ring first, then the interior. An inset fill
            // under a centred stroke otherwise paints fractional edges twice.
            var matrix = canvas.TotalMatrix;
            // WPF quantizes edges to sixteenths before sampling an 8x8 grid.
            static SKRect Align(SKRect r) => new(Snap(r.Left),Snap(r.Top),Snap(r.Right),Snap(r.Bottom));
            float thicknessY = thickness;
            float fillX = (float)(panel.FillRadius ?? Math.Max(0, panel.Radius - panel.Thickness));
            float fillY = fillX;
            var outer = bounds;
            bounds.Inflate(-thickness,-thickness);
            if (matrix.SkewX == 0 && matrix.SkewY == 0 && matrix.ScaleX > 0 && matrix.ScaleY > 0)
            {
                // Emit aligned contours directly in device coordinates.
                // A second transform can move a corner across a sample.
                var device = matrix.MapRect(outer);
                if (panel.SnapToPixels)
                    device = new(MathF.Round(device.Left), MathF.Round(device.Top),
                        MathF.Round(device.Right), MathF.Round(device.Bottom));
                SKRect? clip = viewport is { } v ? Align(matrix.MapRect(v)) : null;
                if (Math.Abs(matrix.ScaleX-matrix.ScaleY) < 1e-6f &&
                    coverage.TryDraw(canvas,device,radius*matrix.ScaleX,
                        thickness*matrix.ScaleX,panel.Stroke,panel.Argb,paint,(float?)panel.FillRadius*matrix.ScaleX,clip)) return;
                // Square controls bypass the rounded-corner coverage cache.
                // Honor the same pixel alignment on this path, including the
                // interior, so adjacent fill and border never share a sample.
                if (panel.SnapToPixels && radius == 0 && fillX == 0)
                {
                    if (viewport is { } controlClip && controlClip.Contains(outer)) clip = device;
                    outer = device;
                    bounds = device;
                    bounds.Inflate(-MathF.Max(1,MathF.Round(thickness*matrix.ScaleX)),
                        -MathF.Max(1,MathF.Round(thickness*matrix.ScaleY)));
                }
                else
                {
                    outer = Align(matrix.MapRect(outer));
                    bounds = Align(matrix.MapRect(bounds));
                }
                canvas.ResetMatrix();
                viewport = clip;
                radius *= matrix.ScaleX;
                thickness *= matrix.ScaleX;
                fillX *= matrix.ScaleX;
                radiusY *= matrix.ScaleY;
                thicknessY *= matrix.ScaleY;
                fillY *= matrix.ScaleY;
            }
            if (viewport is { } area) canvas.ClipRect(area, SKClipOperation.Intersect, true);
            paint.Color = new SKColor(panel.Stroke);
            if (bounds.IsEmpty)
            {
                canvas.DrawRoundRect(outer, radius, radiusY, paint);
                return;
            }
            // A fraction cropped at the edge of a DPI-scaled bitmap
            // should not turn a circular corner into an ellipse. Skia uses
            // different coverage paths for those two primitives. Preserve
            // genuine nonuniform scaling beyond the same subpixel bin.
            static float Vertical(float x, float y) => Snap(x) == Snap(y) ? x : y;
            using var outside = new SKRoundRect();
            outside.SetRect(outer,radius,Vertical(radius,radiusY));
            radius = Math.Max(0,radius-thickness);
            radiusY = Vertical(radius,Math.Max(0,radiusY-thicknessY));
            using var inside = new SKRoundRect();
            inside.SetRect(bounds,radius,radiusY);
            canvas.DrawRoundRectDifference(outside,inside,paint);
            radius = fillX;
            radiusY = Vertical(fillX,fillY);
        }
        paint.Color = new SKColor(panel.Argb);
        canvas.DrawRoundRect(bounds,radius,radiusY,paint);
    }

    public void Dispose()
    {
        KNE.Graphics.Backends.OutputLog.Write?.Invoke($"Skia native={SkiaSharpVersion.Native} submissions={submissions} primitives={primitives} layouts={typography.Layouts}");
        average?.Dispose();
        resample?.Dispose();
        tiles?.Dispose();
        projection?.Dispose();
        backdrop?.Dispose();
        coverage.Dispose();
        Effects.Dispose();
        alpha.Dispose();
        paint.Dispose();
    }
}
