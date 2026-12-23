// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using SkiaSharp;

namespace KNE.Graphics.Backends;

internal interface ITextPainter
{
    int Layouts { get; }
    void Draw(SKCanvas canvas, Rect bounds, Text text, SKPaint paint);
}

// This stage accepts one contiguous UI suffix. Reject interleaving instead
// of moving labels past a later sprite or filter.
internal sealed class SkiaLayer(ITextPainter typography, Action<Draw, Projection> observe) : IDisposable
{
    private readonly SKPaint paint = new() { IsAntialias = true };
    private readonly SKPaint alpha = new();
    private int submissions, primitives;

    public int Split(DrawingFrame frame)
    {
        int start = 0;
        bool text = false;
        for (int i = 0; i < frame.Commands.Length; i++)
        {
            if (frame.Commands[i].GroupOpacity != 1) text = true;
            switch (frame.Commands[i].Paint)
            {
                case Image or Pattern when !text: start = i + 1; break;
                case Text: text = true; break;
                case ApplyProgram when i == frame.Commands.Length - 1 && text: break;
                case Rectangle: break;
                default: throw new NotSupportedException("Skia requires a contiguous UI suffix");
            }
        }
        // No label or translucent group means a native-only control frame for the hand-back test.
        return text ? start : frame.Commands.Length;
    }

    public void Draw(GRContext context, SKSurface surface, DrawingFrame frame, int start)
    {
        if (context.IsAbandoned || surface.Context == null) throw new OutputFault("text", "GPU surface unavailable");
        var canvas = surface.Canvas;
        int original = canvas.SaveCount;
        void Isolate(double opacity)
        {
            alpha.Color = SKColors.White.WithAlpha((byte)Math.Round(opacity*255));
            canvas.SaveLayer(alpha);
        }
        canvas.Save();
        try
        {
            var p = frame.Projection;
            canvas.Translate((float)p.Left, (float)p.Top);
            canvas.Scale((float)p.ScaleX, (float)p.ScaleY);
            // The last filter belongs to the output pass, after the text.
            int end = frame.Commands.Length - (frame.Commands[^1].Paint is ApplyProgram ? 1 : 0);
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
                    canvas.ClipRect(Bounds(draw.Clip), SKClipOperation.Intersect, false);
                    switch (draw.Paint)
                    {
                        case Rectangle panel:
                            if (draw.Opacity != 1)
                            {
                                if (panel.Thickness != 0) Isolate(draw.Opacity);
                                else panel = panel with { Argb = (panel.Argb & 0xFFFFFFu) |
                                    ((uint)Math.Round((panel.Argb >> 24)*draw.Opacity) << 24) };
                            }
                            Panel(canvas, Bounds(draw.Bounds), panel);
                            primitives++;
                            break;
                        case Text label:
                            if (draw.Opacity != 1) Isolate(draw.Opacity);
                            typography.Draw(canvas, draw.Bounds, label, paint);
                            observe(draw, p);
                            break;
                        default: throw new NotSupportedException(draw.Paint.GetType().Name);
                    }
                }
                finally { canvas.RestoreToCount(parent); }
            }
        }
        finally { canvas.RestoreToCount(original); }

        // Flush records pending surface operations. Submit queues them but
        // does not block the CPU. The renderer fences the complete frame.
        surface.Flush(false, false);
        context.Submit(false);
        if (context.IsAbandoned) throw new OutputFault("text", "Skia submission failed");
        submissions++;
    }

    private static SKRect Bounds(Rect r) => SKRect.Create((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height);

    private void Panel(SKCanvas canvas, SKRect bounds, Rectangle panel)
    {
        // Skia centers the stroke on its contour. Inset the path so the
        // outer edge stays inside the logical bounds of the control.
        float inset = (float)panel.Thickness / 2;
        bounds.Inflate(-inset, -inset);
        float radius = Math.Max(0, (float)panel.Radius - inset);
        paint.Style = SKPaintStyle.Fill;
        paint.Color = new SKColor(panel.Argb);
        canvas.DrawRoundRect(bounds, radius, radius, paint);
        if (inset <= 0) return;
        paint.Style = SKPaintStyle.Stroke;
        paint.Color = new SKColor(panel.Stroke);
        paint.StrokeWidth = 2 * inset;
        canvas.DrawRoundRect(bounds, radius, radius, paint);
        paint.Style = SKPaintStyle.Fill;
    }

    public void Dispose()
    {
        Console.WriteLine($"Skia native={SkiaSharpVersion.Native} submissions={submissions} primitives={primitives} layouts={typography.Layouts}");
        alpha.Dispose();
        paint.Dispose();
    }
}
