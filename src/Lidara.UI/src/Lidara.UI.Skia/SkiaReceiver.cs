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

    /// <summary>Align fills and outlines to quarter pixels without changing layout or hit targets.</summary>
    public bool SnapControlEdges { get; init; }

    /// <summary>Sampling for raster images supplied by the host.</summary>
    public Func<string, SKSamplingOptions>? ImageSampling { get; init; }
    private bool disposed;
    private readonly SkiaReceiver? fixedPitch;
    private readonly Dictionary<int,SkiaReceiver?> substitutes=new();

    /// <summary>Metrics of the borrowed monospace face, when configured.</summary>
    public IUiTextMetrics Monospace => fixedPitch ?? this;

    /// <summary>Use a separate shaper so cached glyphs retain their original font.</summary>
    public SkiaReceiver(Func<SKSurface?> surface, Func<string, SKImage?>? images,
        SKTypeface typeface, SKTypeface monospace) : this(surface, images, typeface) =>
        fixedPitch = new(surface, images, monospace);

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
                var node = frame.Nodes[draw.Node];
                if (previous != draw.Node)
                {
                    if (previous >= 0) canvas.Restore();
                    canvas.Save();
                    previous = draw.Node;
                    canvas.ClipRect(Rect(node.Visible), SKClipOperation.Intersect, false);
                    canvas.Translate((float)node.Transform.X, (float)node.Transform.Y);
                    canvas.Scale((float)node.Transform.Scale);
                }
                (draw.Monospace ? fixedPitch ?? this : this).Execute(canvas, draw, node.Transform);
            }
        }
        finally { canvas.RestoreToCount(saved); }
    }

    private void Execute(SKCanvas canvas, UiDraw draw, UiTransform transform)
    {
        paint.Style = SKPaintStyle.Fill;
        paint.Color = new SKColor(draw.Color);
        var rect = Rect(draw.Rect);
        if (SnapControlEdges && draw.Kind is UiPrimitive.Fill or UiPrimitive.Outline)
        {
            // Map both edges independently. Fractional coverage of a fill followed
            // by a stroke can otherwise accumulate backend-specific rounding.
            // Quarter pixels preserve 125% and 150% coordinates. Whole pixels
            // would move half-pixel edges and change the coverage of thin lines.
            float scale = (float)transform.Scale;
            static float Snap(float v, float scale, float offset) =>
                (MathF.Round((v * scale + offset) * 4) / 4 - offset) / scale;
            if (rect.Width * scale >= 1 && rect.Height * scale >= 1)
            {
                float x = (float)transform.X, y = (float)transform.Y;
                rect = new(Snap(rect.Left, scale, x), Snap(rect.Top, scale, y),
                    Snap(rect.Right, scale, x), Snap(rect.Bottom, scale, y));
            }
        }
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
                canvas.DrawImage(image, rect, ImageSampling?.Invoke(draw.Data!) ?? default(SKSamplingOptions));
                break;
            case UiPrimitive.Text:
                font.Size = (float)draw.Size;
                canvas.Save();
                canvas.ClipRect(rect);
                canvas.Translate(-(float)draw.TextOffset, 0);
                if (draw.Layout is GlyphPlan plan)
                {
                    if (draw.Monospace && plan.Rows.Count==1 && plan.Glyphs.Contains((ushort)0))
                        DrawCells(canvas,draw,plan);
                    else DrawPlan(canvas,plan,rect.Left,rect.Top,paint);
                }
                else canvas.DrawText(draw.Data!, rect.Left, rect.Top + (float)draw.Baseline,
                    SKTextAlign.Left, font, paint);
                canvas.Restore();
                break;
            default:
                throw new NotSupportedException($"Unsupported UI primitive {draw.Kind}.");
        }
    }

    private void DrawPlan(SKCanvas canvas,GlyphPlan plan,float x,float y,SKPaint ink)
    {
        if (plan.Glyphs.Length==0) return;
        using var builder=new SKTextBlobBuilder();
        builder.AddPositionedRun(plan.Glyphs,font,plan.Positions);
        using var blob=builder.Build();
        canvas.DrawText(blob,x,y,ink);
    }

    // Only runs with a missing glyph take this path. Fit a complete grapheme
    // into the same cell as the caret, even for a wider system fallback font.
    private void DrawCells(SKCanvas canvas,UiDraw draw,GlyphPlan plan)
    {
        double advance=Measure("M",draw.Size).Width;
        if (advance<=0) return;
        double x=draw.Rect.X;
        foreach (var cluster in plan.Clusters)
        {
            string text=draw.Data!.Substring(cluster.Start,cluster.Length);
            var receiver=this;
            var cell=(GlyphPlan)Shape(text,draw.Size,double.PositiveInfinity);
            if (cell.Glyphs.Contains((ushort)0) && System.Text.Rune.TryGetRuneAt(text,0,out var rune))
            {
                if (!substitutes.TryGetValue(rune.Value,out var fallback))
                {
                    if (substitutes.Count>=32) ClearSubstitutes();
                    using var match=SKFontManager.Default.MatchCharacter(rune.Value);
                    substitutes[rune.Value]=fallback=match==null ? null : new(()=>null,null,match);
                }
                if (fallback!=null)
                {
                    receiver=fallback;
                    cell=(GlyphPlan)receiver.Shape(text,draw.Size,double.PositiveInfinity);
                }
            }
            float scale=(float)Math.Min(1,Math.Min(advance/Math.Max(1,cell.Metrics.Width),
                plan.Metrics.Height/Math.Max(1,cell.Metrics.Height)));
            using var state=new SKAutoCanvasRestore(canvas);
            canvas.Translate((float)x,(float)(draw.Rect.Y+(plan.Metrics.Height-cell.Metrics.Height*scale)/2));
            canvas.Scale(scale);
            receiver.DrawPlan(canvas,cell,0,0,paint);
            x+=advance;
        }
    }

    private void ClearSubstitutes()
    {
        foreach (var substitute in substitutes.Values) substitute?.Dispose();
        substitutes.Clear();
    }

    private static SKRect Rect(UiRect r) =>
        new((float)r.X, (float)r.Y, (float)(r.X + r.Width), (float)(r.Y + r.Height));

    /// <summary>Release only the receiver's own paint and font.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        fixedPitch?.Dispose();
        ClearSubstitutes();
        shaper.Dispose();
        face.Dispose();
        font.Dispose();
        paint.Dispose();
    }
}
