// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using KNE.Graphics.Backends;
using KNE.Graphics.Typography;
using SkiaSharp;
using Xunit;

namespace KNE.Tests.Phase8;

public sealed class LidaraAnimatedInkTests
{
    private sealed class Painter(TextEngine engine) : ITextPainter
    {
        public int Layouts => engine.Layouts;

        public void Draw(SKCanvas canvas, Rect bounds, Text text, SKPaint paint, double? scale, double seconds)
        {
            var saves = canvas.SaveCount;
            engine.Draw(canvas, bounds, text, paint, scale, seconds);
            Assert.Equal(saves, canvas.SaveCount);
        }
    }

    [Fact]
    public void ReplayingTheSameGlyphsKeepsTheOriginalPhaseAndPaint()
    {
        if (!OperatingSystem.IsWindows()) return; // Windows reference fonts.
        using var engine = new TextEngine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts));
        using var layer = new SkiaLayer(new Painter(engine), (_, _) => { });
        var label = new Text("Привет", "Segoe UI", "ru", 48, 400, 0xFFFFFFFF, [])
        {
            Motion = new("wave", 2, true, 0, 0),
            UseFrameTime = true
        };
        Rect bounds = new(0, 0, 1280, 720);
        var plan = FramePlan.Compose([new(bounds, bounds, label)], ResourceTable.Empty);
        var first = new DrawingFrame(new(1,1,1,1), new(0,0,1,1), TimeSpan.Zero, plan)
            { Width = 1280, Height = 720 };
        var next = first with { Time = TimeSpan.FromMilliseconds(125) };
        var fixedPhase = label with { UseFrameTime = false, Seconds = .125 };
        var before = layer.Thumbnail(first);
        var animated = layer.Thumbnail(next);
        Assert.False(before.SequenceEqual(animated));
        Assert.Equal(animated, layer.Thumbnail(first.WithCommands([new(bounds,bounds,fixedPhase)])));

        // A mask, transformed ink and a second font size should leave no
        // state behind for the original cached run or a fresh layout.
        var decorated = label with
        {
            Spans = [new(0, 6, 700, false, 32, 0xFF00FF00)
            {
                Decoration = new(false,false,null,null,"blur",true,false,true,15,1.1)
            }]
        };
        var special = next.WithCommands([new(bounds,bounds,decorated)]);
        var styled = layer.Thumbnail(special);
        Assert.False(animated.SequenceEqual(styled));
        Assert.Equal(before, layer.Thumbnail(first));
        engine.ClearCache();
        Assert.Equal(styled, layer.Thumbnail(special));
        Assert.Equal(animated, layer.Thumbnail(next));
    }
}
