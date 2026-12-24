// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using Lidara.UI.Core;
using Lidara.UI.Skia;
using SkiaSharp;

// Geometry target for the package-only smoke test. Nothing is borrowed from a host application.
SKSurface? current = null;
using var receiver = new SkiaReceiver(() => current);
using var root = new UiRoot(receiver, receiver);
root.SetContent(Box("panel", new(new(UiFlow.Column, Padding: 24, Gap: 16), Fill: 0xff161d2e),
    Box("title", new(Text: new("Lidara.UI", 28, 0xfff5f8ff))),
    Box("strips", new(new(UiFlow.Row, Height: 136, Gap: 16)),
        Strip("A", 0xff6fdabb), Strip("B", 0xff94b9ff), Strip("C", 0xffffb689)),
    Box("caption", new(Text: new("640 × 360", 18, 0xffced7ec))),
    Box("line", new(new(Height: 34), Outline: 0xff94b9ff, StrokeWidth: 2))));

foreach (var (w, h, dpi) in new[] { (1280, 720, 96), (640, 480, 96), (1898, 1024, 144), (1265, 682, 96) })
{
    using var surface = SKSurface.Create(new SKImageInfo(w, h));
    current = surface;
    surface.Canvas.Clear(SKColors.Black);
    root.SetViewport(new(w, h, dpi, new(640, 360)));
    if (!root.TryPresent() || root.TryPresent()) throw new InvalidOperationException("Unexpected delivery.");
    var frame = root.LastPresented!.Value;
    var middle = frame.Nodes.Single(n => n.Key == "B").Visible;
    int x = (int)(middle.X + middle.Width / 2), y = (int)(middle.Y + middle.Height / 2);
    using var snapshot = surface.Snapshot();
    using var pixels = SKBitmap.FromImage(snapshot);
    if (frame.Hit(x, y)?.Semantics.Name != "B" || pixels.GetPixel(x, y) != new SKColor(0xff94b9ff))
        throw new InvalidOperationException("Geometry and pixels disagree.");

    if (args.Length != 0)
    {
        Directory.CreateDirectory(args[0]);
        using var png = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        using var file = File.Create(Path.Combine(args[0], $"frame-{w}x{h}.png"));
        png.SaveTo(file);
    }
    current = null;
    root.SetViewport(default);
    if (root.TryPresent() || root.LastPresented != null) throw new InvalidOperationException("Stale target.");
}
Console.WriteLine("Lidara.UI.Skia: 4 surfaces, geometry and pixels verified");

static UiElement Box(string key, UiVisual visual, params UiElement[] children) =>
    UiElement.Create<Target, UiVisual>(key, visual, children);

static UiElement Strip(string key, uint fill) => Box(key, new(new(Width: 184, Padding: 14),
    Semantics: new("image", key), HitTest: true, Fill: fill, Text: new(key, 24, 0xff161d2e)));

sealed class Target : UiComponent<UiVisual>
{
    protected override UiVisual Describe() => Parameters;
}
