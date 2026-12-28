// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using Lidara.UI.Core;
using SkiaSharp;
using System.Runtime.InteropServices;

namespace Lidara.UI.Skia;

/// <summary>
/// Paint a transparent UI layer onto the host's current surface. The host owns the
/// surface, typeface, images, clearing and presentation. Use on the owning thread.
/// </summary>
public sealed partial class SkiaReceiver : IFrameReceiver, IUiTextMetrics, IDisposable
{
    private readonly Func<SKSurface?> acquire;
    private readonly Func<string, SKImage?>? resolve;
    private readonly SKPaint paint = new() { IsAntialias = true };
    private readonly SKFont font;
    private bool disposed;

    /// <summary>Acquire the borrowed surface once per frame. Images are borrowed for the duration of a draw.</summary>
    public SkiaReceiver(Func<SKSurface?> surface, Func<string, SKImage?>? images = null, SKTypeface? typeface = null)
    {
        acquire = surface ?? throw new ArgumentNullException(nameof(surface));
        resolve = images;
        font = new SKFont(typeface ?? SKTypeface.Default) { Subpixel = true };
        face = new HarfBuzzSharp.Face((_, tag) =>
        {
            if (!font.Typeface.TryGetTableData(tag, out var bytes) || bytes.Length == 0)
                return HarfBuzzSharp.Blob.Empty;
            // HarfBuzz can cache this table past the callback. In 8.3.1.3
            // FromStream exposes a movable managed buffer as read-only.
            // Duplicate synchronously while pinned, then release the pin.
            var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                return new HarfBuzzSharp.Blob(pin.AddrOfPinnedObject(), bytes.Length,
                    HarfBuzzSharp.MemoryMode.Duplicate);
            }
            finally { pin.Free(); }
        });
        shaper = new HarfBuzzSharp.Font(face);
        shaper.SetFunctionsOpenType();
    }

    /// <summary>Measure one plain line using the same font and logical size as drawing.</summary>
    public UiLine Measure(string text, double size)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return Shape(text, size, double.PositiveInfinity).Metrics;
    }

    /// <summary>Replay on the current surface. A missing target leaves the revision pending for retry.</summary>
    public void Receive(UiFrame frame)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (frame.Viewport is not { IsEmpty: false }) return;
        var surface = acquire() ?? throw new InvalidOperationException("UI surface unavailable.");
        Draw(surface.Canvas, frame);
    }

    /// <summary>Replay on a borrowed canvas inside the host's render pass. No surface or readback is needed.</summary>
    public void Draw(SKCanvas canvas, UiFrame frame)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(canvas);
        if (frame.Viewport is not { IsEmpty: false } viewport) return;
        // A stale or partially clipped target would leave active hit regions
        // over pixels that cannot be drawn. Reject it before the first command.
        var bounds = canvas.DeviceClipBounds;
        if (!canvas.IsClipRect || bounds.Left > 0 || bounds.Top > 0 ||
            bounds.Right < viewport.PixelWidth || bounds.Bottom < viewport.PixelHeight)
            throw new InvalidOperationException("The surface does not cover the UI viewport.");
        // Never leak a transform or clip back into the host, including on an
        // image resolution failure. Projection is already in physical pixels.
        int saved = canvas.Save();
        try
        {
            canvas.ResetMatrix();
            int previous = -1;
            foreach (var draw in frame.Commands)
            {
                if (previous != draw.Node)
                {
                    if (previous >= 0) canvas.Restore();
                    canvas.Save();
                    previous = draw.Node;
                    var node = frame.Nodes[draw.Node];
                    canvas.ClipRect(Rect(node.Visible), SKClipOperation.Intersect, false);
                    canvas.Translate((float)node.Transform.X, (float)node.Transform.Y);
                    canvas.Scale((float)node.Transform.Scale);
                }
                Execute(canvas, draw);
            }
        }
        finally { canvas.RestoreToCount(saved); }
    }

    private void Execute(SKCanvas canvas, UiDraw draw)
    {
        paint.Style = SKPaintStyle.Fill;
        paint.Color = new SKColor(draw.Color);
        var rect = Rect(draw.Rect);
        switch (draw.Kind)
        {
            case UiPrimitive.Fill:
                canvas.DrawRect(rect, paint);
                break;
            case UiPrimitive.Outline:
                float width = (float)draw.Size;
                if (width * 2 < Math.Min(rect.Width, rect.Height))
                {
                    rect.Inflate(-width / 2, -width / 2);
                    paint.Style = SKPaintStyle.Stroke;
                    paint.StrokeWidth = width;
                }
                canvas.DrawRect(rect, paint);
                break;
            case UiPrimitive.Image:
                var image = resolve?.Invoke(draw.Data!) ??
                    throw new InvalidOperationException($"Missing UI image '{draw.Data}'.");
                canvas.DrawImage(image, rect);
                break;
            case UiPrimitive.Text:
                font.Size = (float)draw.Size;
                canvas.Save();
                canvas.ClipRect(rect);
                canvas.Translate(-(float)draw.TextOffset, 0);
                if (draw.Layout is GlyphPlan plan)
                {
                    if (plan.Glyphs.Length > 0)
                    {
                        using var builder = new SKTextBlobBuilder();
                        builder.AddPositionedRun(plan.Glyphs, font, plan.Positions);
                        using var blob = builder.Build();
                        canvas.DrawText(blob, rect.Left, rect.Top, paint);
                    }
                }
                else canvas.DrawText(draw.Data!, rect.Left, rect.Top + (float)draw.Baseline,
                    SKTextAlign.Left, font, paint);
                canvas.Restore();
                break;
            default:
                throw new NotSupportedException($"Unsupported UI primitive {draw.Kind}.");
        }
    }

    private static SKRect Rect(UiRect r) =>
        new((float)r.X, (float)r.Y, (float)(r.X + r.Width), (float)(r.Y + r.Height));

    /// <summary>Release only the receiver's own paint and font.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        shaper.Dispose();
        face.Dispose();
        font.Dispose();
        paint.Dispose();
    }
}
