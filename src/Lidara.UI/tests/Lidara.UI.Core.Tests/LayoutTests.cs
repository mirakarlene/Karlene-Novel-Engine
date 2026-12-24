// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using Xunit;

namespace Lidara.UI.Core.Tests;

public sealed class LayoutTests
{
    private sealed class Box : UiComponent<UiVisual>
    {
        protected override UiVisual Describe() => Parameters;
    }

    private sealed class Host : IFrameReceiver, IUiTextMetrics
    {
        public bool Reject;
        public UiLine Measure(string text, double size) => new(size * text.Length, size, size * .75);
        public void Receive(UiFrame frame)
        {
            if (Reject) throw new IOException("lost");
        }
    }

    private static UiElement Item(string key, UiVisual visual, params UiElement[] children) =>
        UiElement.Create<Box, UiVisual>(key, visual, children);

    private static UiFrame Present(UiRoot root)
    {
        Assert.True(root.TryPresent());
        return root.LastPresented!.Value;
    }

    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(192)]
    public void AdjacentTargetsHaveHalfOpenEdgesAtEveryDpi(int dpi)
    {
        using var root = new UiRoot(new Host());
        root.SetViewport(new(640, 480, dpi));
        var visual = new UiVisual(new(Width: 40, Height: 20), HitTest: true, Fill: 0xffaa6600);
        root.SetContent(Item("stack", new(new(UiFlow.Row, Padding: 2)),
            Item("one", visual), Item("two", visual)));
        var frame = Present(root);
        double scale = dpi / 96d;
        Assert.Equal(new UiRect(2 * scale, 2 * scale, 40 * scale, 20 * scale), frame.Nodes[1].Visible);
        Assert.Equal("two", frame.Hit(42 * scale, 2 * scale)?.Key);
        Assert.Equal("one", frame.Hit(Math.BitDecrement(42 * scale), 2 * scale)?.Key);
        Assert.Null(frame.Hit(82 * scale, 2 * scale));
        Assert.Null(frame.Hit(2 * scale, 22 * scale));
        Assert.Null(frame.Hit(-1, 0));
        Assert.Null(frame.Hit(Math.BitDecrement(2 * scale), 2 * scale));
        Assert.Null(frame.Hit(2 * scale, Math.BitDecrement(2 * scale)));
        Assert.Equal("two", frame.Hit(Math.BitDecrement(82 * scale), Math.BitDecrement(22 * scale))?.Key);
    }

    [Theory]
    [InlineData(1280, 720, 96)]
    [InlineData(640, 480, 96)]
    [InlineData(1898, 1024, 144)]
    [InlineData(1265, 682, 96)]
    public void CanvasFitsOnceWithNoHitInMargins(int width, int height, int dpi)
    {
        using var root = new UiRoot(new Host());
        root.SetViewport(new(width, height, dpi, new(1280, 720)));
        root.SetContent(Item("canvas", new(HitTest: true)));
        var frame = Present(root);
        var node = Assert.Single(frame.Nodes);
        var scale = Math.Min(width / 1280d, height / 720d);
        Assert.Equal(1280 * scale, node.Visible.Width, 8);
        Assert.Equal(720 * scale, node.Visible.Height, 8);
        Assert.Equal((width - 1280 * scale) / 2, node.Visible.X, 8);
        Assert.Equal((height - 720 * scale) / 2, node.Visible.Y, 8);
        Assert.Null(frame.Hit(0, height));
        Assert.Null(frame.Hit(width, 0));
        if (width * 9 != height * 16) Assert.Null(frame.Hit(0, 0));
        var center = node.Transform.ToLocal(width / 2d, height / 2d);
        Assert.Equal(640, center.X, 8);
        Assert.Equal(360, center.Y, 8);
    }

    [Fact]
    public void MovingAndClippingAnOverlayUsesTheSamePixelsForActionsAndSemantics()
    {
        using var root = new UiRoot(new Host());
        root.SetViewport(new(100, 80));
        var front = new UiVisual(new(Width: 40, Height: 25), new(-10, 5, 2),
            new("button", "Next", Action: "press"), true, Fill: 0xff441100);
        UiElement Scene(UiVisual v) => Item("panel", new(new(Padding: 5)),
            Item("behind", new(HitTest: true)), Item("front", v));
        root.SetContent(Scene(front));
        var first = Present(root);
        var node = first.Nodes[2];
        Assert.Equal(new UiRect(-5, 10, 80, 50), node.Bounds);
        Assert.Equal(new UiRect(5, 10, 70, 50), node.Visible);
        Assert.Equal("Next", first.Hit(5, 10)?.Semantics.Name);
        Assert.Equal("behind", first.Hit(75, 10)?.Key);
        Assert.Equal(node.Order, Assert.Single(first.Commands).Node);
        long count = root.LayoutStatistics.Measured;
        root.SetContent(Scene(front with { Placement = new(70, 60) }));
        var moved = Present(root);
        Assert.Equal(new UiRect(75, 65, 20, 10), moved.Nodes[2].Visible);
        Assert.Equal(node.Id, moved.Hit(75, 65)?.Id);
        Assert.Equal("behind", moved.Hit(5, 10)?.Key);
        Assert.Equal("front", first.Hit(5, 10)?.Key);
        Assert.Equal(count, root.LayoutStatistics.Measured);
        root.SetContent(Scene(front with { Semantics = new(Disabled: true) }));
        Assert.Equal("behind", Present(root).Hit(5, 10)?.Key);
    }

    [Theory]
    [InlineData(UiFlow.ScrollColumn)]
    [InlineData(UiFlow.ScrollRow)]
    public void ScrollExtentClampsAndFullyHiddenChildrenAreOffscreen(UiFlow flow)
    {
        using var root = new UiRoot(new Host());
        root.SetViewport(new(50, 50));
        var child = new UiVisual(new(Width: 30, Height: 30), HitTest: true, Fill: 0xff112244);
        UiElement List(double offset) => Item("scroll", new(new(flow, Gap: 2), new(Scroll: offset)),
            Item("one", child), Item("two", child), Item("three", child));
        root.SetContent(List(-10));
        var first = Present(root);
        Assert.Equal("one", first.Hit(0, 0)?.Key);
        Assert.True(first.Nodes[3].Visible.IsEmpty);
        root.SetContent(List(200));
        var last = Present(root);
        Assert.True(last.Nodes[1].Visible.IsEmpty);
        Assert.Equal("two", last.Hit(0, 0)?.Key);
        Assert.Equal("three", last.Hit(20, 20)?.Key);
        Assert.Equal(2, last.Commands.Count);
        Assert.Equal(4, root.LayoutStatistics.Measured);
    }

    [Fact]
    public void ColorOnlyAndIdleTicksDoNotMeasureOrReposition()
    {
        var host = new Host();
        using var root = new UiRoot(host, host);
        root.SetViewport(new(320, 100));
        UiElement Scene(uint color, double size) => Item("panel", new(new(UiFlow.Column, Gap: 4)),
            Item("label", new(Text: new("Test", size, color))),
            Item("rule", new(new(Height: 2), Outline: 0xff123456)));
        root.SetContent(Scene(0xff112233, 12));
        var first = Present(root);
        var stats = root.LayoutStatistics;
        Assert.Equal(3, stats.Measured);
        Assert.Equal(1, stats.Lines);
        Assert.Equal(16, first.Nodes[2].Visible.Y);
        root.SetContent(Scene(0xff334455, 12));
        var second = Present(root);
        Assert.Equal(stats.Measured, root.LayoutStatistics.Measured);
        Assert.Equal(stats.Arranged, root.LayoutStatistics.Arranged);
        Assert.Equal(stats.Lines, root.LayoutStatistics.Lines);
        Assert.Equal(0xff334455, second.Commands[0].Color);
        Assert.Equal(0xff112233, first.Commands[0].Color);
        Assert.Equal(9, second.Commands[0].Baseline);
        stats = root.LayoutStatistics;
        for (int i = 0; i < 120; i++) Assert.False(root.TryPresent());
        Assert.Equal(stats, root.LayoutStatistics);
        root.SetContent(Scene(0xff334455, 20));
        Assert.Equal(24, Present(root).Nodes[2].Visible.Y);
        Assert.Equal(2, root.LayoutStatistics.Lines);
        Assert.Equal(stats.Measured + 2, root.LayoutStatistics.Measured);
    }

    [Fact]
    public void EmptyLostAndRejectedTargetsNeverPublishUnacceptedGeometry()
    {
        var host = new Host();
        using var root = new UiRoot(host);
        root.SetViewport(new(100, 50));
        root.SetContent(Item("old", new(HitTest: true)));
        var initial = Present(root);
        root.SetContent(Item("new", new(HitTest: true)));
        host.Reject = true;
        Assert.Throws<IOException>(() => root.TryPresent());
        Assert.Equal(initial, root.LastPresented);
        root.InvalidateSurface();
        Assert.Null(root.LastPresented);
        Assert.Throws<IOException>(() => root.TryPresent());
        Assert.Null(root.LastPresented);
        host.Reject = false;
        Assert.Equal("new", Present(root).Hit(90, 45)?.Key);
        root.SetViewport(new(100, 0));
        Assert.False(root.TryPresent());
        Assert.Null(root.LastPresented);
        root.SetViewport(new(200, 80, 192));
        var restored = Present(root);
        Assert.Equal(new UiRect(0, 0, 100, 40), restored.Nodes[0].Local);
        Assert.Equal("new", restored.Hit(190, 75)?.Key);
        Assert.Equal(2, root.Statistics.Created);
        root.SetViewport(new(200, 80, 192));
        Assert.False(root.TryPresent());
        Assert.Throws<ArgumentOutOfRangeException>(() => root.SetViewport(new(-1, 100)));
        Assert.Throws<ArgumentOutOfRangeException>(() => root.SetViewport(new(50, 50, double.NaN)));
    }

    [Fact]
    public void InputDuringDeliveryCannotTearAFrame()
    {
        var sink = new ResizeReceiver();
        using var root = new UiRoot(sink);
        sink.Resize = () => root.SetViewport(new(200, 120));
        root.SetViewport(new(100, 100));
        root.SetContent(Item("canvas", new(Fill: 0xff222222)));
        Assert.True(root.TryPresent());
        Assert.Null(root.LastPresented);
        Assert.Equal(100, sink.Last.Nodes[0].Bounds.Width);
        Assert.Equal(200, Present(root).Nodes[0].Bounds.Width);
        Assert.False(root.TryPresent());
    }

    private sealed class ResizeReceiver : IFrameReceiver
    {
        public UiFrame Last;
        public Action? Resize;
        public void Receive(UiFrame frame)
        {
            Last = frame;
            Resize?.Invoke();
        }
    }
}
