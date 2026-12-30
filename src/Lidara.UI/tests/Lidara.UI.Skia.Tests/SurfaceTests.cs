// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using Lidara.UI.Core;
using SkiaSharp;
using Xunit;

namespace Lidara.UI.Skia.Tests;

public sealed class SurfaceTests
{
    private sealed class Box : UiComponent<UiVisual>
    {
        protected override UiVisual Describe() => Parameters;
    }

    private static UiElement Item(string key, UiVisual visual, params UiElement[] children) =>
        UiElement.Create<Box, UiVisual>(key, visual, children);

    [Fact]
    public void FillsOutlinesAndImagesUseTheVisibleHitRectangleAndRestoreCanvas()
    {
        using var surface = SKSurface.Create(new SKImageInfo(120, 80));
        using var tile = new SKBitmap(2, 2);
        tile.Erase(SKColors.Blue);
        using var image = SKImage.FromBitmap(tile);
        using var sink = new SkiaReceiver(() => surface, key => key == "tile" ? image : null);
        using var root = new UiRoot(sink);
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Black);
        canvas.Translate(3, 5);
        var matrix = canvas.TotalMatrix;
        int saved = canvas.SaveCount;
        root.SetViewport(new(120, 80, 192));
        root.SetContent(Item("container", new(new(Padding: 4), Fill: 0xff00ff00),
            Item("image", new(new(Width: 40, Height: 20), new(30, 2),
                new("image", "Tile"), true, Image: "tile", Outline: 0xffff0000))));
        Assert.True(root.TryPresent());
        var frame = root.LastPresented!.Value;
        Assert.Equal([UiPrimitive.Fill, UiPrimitive.Image, UiPrimitive.Outline],
            frame.Commands.Select(c => c.Kind));
        Assert.Equal(saved, canvas.SaveCount);
        Assert.Equal(matrix, canvas.TotalMatrix);
        using var snapshot = surface.Snapshot();
        using var pixels = SKBitmap.FromImage(snapshot);
        Assert.Equal(SKColors.Red, pixels.GetPixel(68, 15));
        Assert.Equal(SKColors.Blue, pixels.GetPixel(100, 25));
        for (int y = 0; y < 80; y++)
        for (int x = 0; x < 120; x++)
        {
            bool painted = pixels.GetPixel(x, y) != SKColors.Lime;
            Assert.Equal(painted, frame.Hit(x + .5, y + .5) != null);
            Assert.Equal(painted, frame.Nodes[1].Visible.Contains(x + .5, y + .5));
        }
    }

    [Fact]
    public void FractionalIconsCanUseLinearFilteringWithoutChangingOtherImagesOrHitTargets()
    {
        using var surface = SKSurface.Create(new SKImageInfo(60, 30));
        using var tile = new SKBitmap(2, 1);
        tile.SetPixel(0, 0, SKColors.Black);
        tile.SetPixel(1, 0, SKColors.White);
        using var image = SKImage.FromBitmap(tile);
        using var sink = new SkiaReceiver(() => surface, _ => image)
        {
            SnapControlEdges = true,
            ImageSampling = key => key == "icon" ? new(SKFilterMode.Linear) : default
        };
        using var root = new UiRoot(sink);
        root.SetViewport(new(60, 30, 144));
        root.SetContent(Item("container", new(Fill: 0xff000000),
            Item("icon", new(new(Width: 10, Height: 10), new(0, 0),
                new("image", "Icon"), true, Image: "icon")),
            Item("other", new(new(Width: 10, Height: 10), new(20, 0),
                new("image", "Map"), true, Image: "map")),
            Item("box", new(new(Width: 10, Height: 4), new(0, 12.06),
                new("button", "Box"), true, Fill: 0xffffffff))));
        Assert.True(root.TryPresent());
        var frame = root.LastPresented!.Value;
        using var snapshot = surface.Snapshot();
        using var pixels = SKBitmap.FromImage(snapshot);
        Assert.InRange(pixels.GetPixel(7, 7).Red, (byte)120, (byte)135);
        Assert.Contains(pixels.GetPixel(37, 7).Red, new byte[] { 0, 255 });
        Assert.Equal(18.09, frame.Nodes[3].Bounds.Y, 4);
        Assert.Equal(SKColors.White, pixels.GetPixel(3, 18));
        Assert.Equal("box", frame.Hit(3.5, 18.5)?.Key);
    }

    [Fact]
    public void MissingSurfaceOrImageRetriesWithoutTakingOwnershipOfHostResources()
    {
        using var replacement = SKSurface.Create(new SKImageInfo(40, 40));
        using var bitmap = new SKBitmap(1, 1);
        bitmap.Erase(SKColors.Red);
        using var tile = SKImage.FromBitmap(bitmap);
        SKSurface? current = null;
        SKImage? texture = null;
        using (var sink = new SkiaReceiver(() => current, _ => texture))
        using (var root = new UiRoot(sink))
        {
            root.SetViewport(new(40, 40));
            root.SetContent(Item("art", new(Image: "image")));
            Assert.Throws<InvalidOperationException>(() => root.TryPresent());
            current = replacement;
            var count = current.Canvas.SaveCount;
            Assert.Throws<InvalidOperationException>(() => root.TryPresent());
            Assert.Equal(count, current.Canvas.SaveCount);
            Assert.Null(root.LastPresented);
            texture = tile;
            Assert.True(root.TryPresent());
            current.Canvas.Clear(SKColors.Green);
            root.InvalidateSurface();
            Assert.True(root.TryPresent());
            Assert.Equal(1, root.LayoutStatistics.Measured);
        }
        using var image = replacement.Snapshot();
        using var pixels = SKBitmap.FromImage(image);
        Assert.Equal(SKColors.Red, pixels.GetPixel(5, 5));
        Assert.Equal(1, tile.Width);
    }

    [Fact]
    public void ResizeWaitsForATargetCoveringTheWholeViewport()
    {
        using var small = SKSurface.Create(new SKImageInfo(10, 10));
        using var full = SKSurface.Create(new SKImageInfo(20, 20));
        var target = small;
        using var sink = new SkiaReceiver(() => target);
        using var root = new UiRoot(sink);
        root.SetContent(Item("button", new(HitTest: true, Fill: 0xff225588)));
        root.SetViewport(new(10, 10));
        Assert.True(root.TryPresent());
        root.SetViewport(new(20, 20));
        Assert.Throws<InvalidOperationException>(() => root.TryPresent());
        Assert.Null(root.LastPresented);
        target = full;
        full.Canvas.Save();
        full.Canvas.ClipRect(new SKRect(0, 0, 12, 12));
        Assert.Throws<InvalidOperationException>(() => root.TryPresent());
        Assert.Null(root.LastPresented);
        full.Canvas.Restore();
        Assert.True(root.TryPresent());
        Assert.Equal("button", root.LastPresented!.Value.Hit(19, 19)?.Key);
    }

    [Theory]
    [InlineData(1280, 720, 96)]
    [InlineData(640, 480, 96)]
    [InlineData(1898, 1024, 144)]
    [InlineData(1265, 682, 96)]
    public void RestoredTargetsReceiveIdenticalGeometryCommandsAndPixels(int width, int height, int dpi)
    {
        using var tile = new SKBitmap(2, 2);
        tile.Erase(SKColors.Coral);
        using var image = SKImage.FromBitmap(tile);
        SKSurface? target = null;
        using var sink = new SkiaReceiver(() => target, _ => image);
        using var root = new UiRoot(sink, sink);
        var viewport = new UiViewport(width, height, dpi, new(1280, 720));
        root.SetContent(Item("layer", new(new(Padding: 20), Fill: 0xff102040),
            Item("label", new(new(Width: 250, Height: 80, Padding: 8), new(12.25, 30.75),
                new("button", "Next"), true, Image: "tile", Outline: 0xffeeeeee,
                Text: new("Next", 20, 0xff000000)))));

        (UiFrame Frame, byte[] Pixels) Capture()
        {
            using var surface = SKSurface.Create(new SKImageInfo(width, height));
            surface.Canvas.Clear(SKColors.Black);
            target = surface;
            root.SetViewport(viewport);
            Assert.True(root.TryPresent());
            target = null;
            using var snapshot = surface.Snapshot();
            using var pixels = SKBitmap.FromImage(snapshot);
            return (root.LastPresented!.Value, pixels.Bytes);
        }

        var before = Capture();
        root.SetViewport(default);
        Assert.False(root.TryPresent());
        Assert.Null(root.LastPresented);
        var after = Capture();
        Assert.True(after.Frame.Revision > before.Frame.Revision);
        Assert.Equal(before.Frame.Nodes.ToArray(), after.Frame.Nodes.ToArray());
        Assert.Equal(before.Frame.Commands.ToArray(), after.Frame.Commands.ToArray());
        Assert.Equal(4, after.Frame.Commands.Count);
        Assert.True(before.Pixels.AsSpan().SequenceEqual(after.Pixels));
        Assert.Equal(1, root.LayoutStatistics.Lines);
    }

    [Fact]
    public void SingleLineTextUsesMeasuredBaselineAndClipsToPadding()
    {
        using var surface = SKSurface.Create(new SKImageInfo(100, 50));
        surface.Canvas.Clear(SKColors.White);
        using var sink = new SkiaReceiver(() => surface);
        using var root = new UiRoot(sink, sink);
        const string label = "Параметры проекта";
        var line = sink.Measure(label, 18);
        Assert.True(line.Width > 100);
        root.SetViewport(new(100, 50));
        root.SetContent(Item("text", new(new(Padding: 6), Text: new(label, 18, 0xff000000))));
        Assert.True(root.TryPresent());
        var command = Assert.Single(root.LastPresented!.Value.Commands);
        Assert.Equal(line.Baseline, command.Baseline);
        using var snapshot = surface.Snapshot();
        using var pixels = SKBitmap.FromImage(snapshot);
        int ink = 0;
        for (int y = 0; y < 50; y++)
        for (int x = 0; x < 100; x++)
        {
            if (pixels.GetPixel(x, y) == SKColors.White) continue;
            ink++;
            Assert.True(command.Rect.Contains(x, y));
        }
        Assert.True(ink > 0);
    }
}
