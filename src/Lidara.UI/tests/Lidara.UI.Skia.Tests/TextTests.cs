// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using System.Globalization;
using Lidara.UI.Core;
using SkiaSharp;
using Xunit;

namespace Lidara.UI.Skia.Tests;

public sealed class TextTests
{
    [Fact]
    public void MonospaceUsesSeparateMetricsAndHandlesMissingGlyphsAcrossRepaints()
    {
        using var target=SKSurface.Create(new SKImageInfo(240,48));
        using var face=SKTypeface.FromFamilyName("Segoe UI");
        using var mono=SKTypeface.FromFamilyName("Consolas");
        using var host=new SkiaReceiver(()=>target,null,face,mono);
        using var root=new UiRoot(host,host);
        root.SetViewport(new(240,48));
        foreach (var color in new uint[]{0xffaabbcc,0xffccbbaa})
        {
            const string text="W.i 終 🎮";
            root.SetContent(UiElement.Create<Box,UiVisual>("line",new(Text:new(text,14,color){Monospace=true})));
            Assert.True(root.TryPresent());
            var draw=Assert.Single(root.LastPresented!.Value.Commands);
            Assert.True(draw.Monospace);
            Assert.Equal(host.Monospace.Measure(text,14),draw.Layout!.Metrics);
            Assert.NotSame(host,host.Monospace);
        }
    }

    [Fact]
    public void FontTablesSurviveCompactingCollections()
    {
        using var font = SKTypeface.FromFamilyName("Segoe UI");
        using var receiver = new SkiaReceiver(()=>null,typeface:font);
        const string text = "Выбор с таймером · Sample 01234";
        var before = receiver.Shape(text,16,360);
        Assert.True(before.Metrics.Width>0);
        for (int i=0;i<3;i++)
        {
            // A long-lived shaper must not retain pointers into movable
            // arrays even after thousands of short-lived editor updates.
            GC.Collect(GC.MaxGeneration,GCCollectionMode.Forced,blocking:true,compacting:true);
            GC.WaitForPendingFinalizers();
            for (int j=0;j<1000;j++)
            {
                var line = receiver.Shape($"Sample {j:D5}",15,160);
                Assert.True(line.Metrics.Width>0);
            }
            var after = receiver.Shape(text,16,360);
            Assert.Equal(before.Metrics,after.Metrics);
            Assert.Equal(before.Clusters.ToArray(),after.Clusters.ToArray());
        }
    }

    private sealed class Box : UiComponent<UiVisual>
    {
        protected override UiVisual Describe() => Parameters;
    }

    [Theory]
    [InlineData("е\u0301👨‍👩‍👧‍👦𐐷")]
    [InlineData("Сохранить ответ в переменную")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ")]
    [InlineData("テスト漢字 \U0010ffff")]
    [InlineData("office  \r\n\n")]
    [InlineData("אבג 123")]
    public void LayoutAndRenderingShareGraphemeBoundaries(string value)
    {
        using var target = SKSurface.Create(new SKImageInfo(100, 800));
        using var face = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Italic);
        using var host = new SkiaReceiver(() => target, typeface: face);
        using var root = new UiRoot(host, host);
        root.SetViewport(new(100, 800));
        UiElement Text(uint color) => UiElement.Create<Box, UiVisual>("text",
            new(Text: new(value, 16, color, Wrap: true)));
        root.SetContent(Text(0xff000000));
        Assert.True(root.TryPresent());
        var draw = Assert.Single(root.LastPresented!.Value.Commands);
        var plan = draw.Layout!;
        Assert.Equal(draw.Baseline, plan.Metrics.Baseline);
        var boundaries = StringInfo.ParseCombiningCharacters(value).Append(value.Length).ToHashSet();
        Assert.All(plan.Clusters, cell =>
        {
            Assert.Contains(cell.Start, boundaries);
            Assert.Contains(cell.Start + cell.Length, boundaries);
            var b = cell.Bounds;
            Assert.Contains(plan.Hit(b.X + b.Width / 4, b.Y + 1), boundaries);
        });
        Assert.All(plan.Rows, row =>
        {
            Assert.Contains(row.Start, boundaries);
            Assert.Contains(row.End, boundaries);
            Assert.InRange(row.Baseline, row.Top, row.Top + row.Height);
        });
        if (value.StartsWith("ABC")) Assert.True(plan.Rows.Count > 1);
        if (value.EndsWith('\n')) Assert.Equal(value.Length, plan.Hit(0, plan.Metrics.Height));
        if (value.StartsWith('א'))
        {
            Assert.Equal("123", string.Concat(plan.Clusters.Where(c => char.IsDigit(value[c.Start])).Select(c => value[c.Start])));
            var rtl = plan.Clusters.Where(c => c.RightToLeft).ToArray();
            Assert.True(rtl[0].Start > rtl[^1].Start);
            var last = rtl[^1].Bounds;
            Assert.Equal(0, plan.Hit(last.X + last.Width * .9, last.Y));
        }
        root.SetContent(Text(0xff229922));
        Assert.True(root.TryPresent());
        Assert.Same(plan, Assert.Single(root.LastPresented!.Value.Commands).Layout);
        Assert.Equal(1, root.LayoutStatistics.Lines);
    }

    [Fact]
    public void LongSingleLineUsesSameOffsetForClickAndComposition()
    {
        using var target = SKSurface.Create(new SKImageInfo(100, 60));
        using var host = new SkiaReceiver(() => target);
        using var root = new UiRoot(host, host);
        root.SetViewport(new(100, 60));
        var edit = new UiEditor("abcdefghijklmnopqrstuv", singleLine: true);
        root.SetContent(UiElement.Create<Box, UiVisual>("field",
            new(new(Padding: 4), HitTest: true, Editor: edit, Text: new("", 18, 0xff000000))));
        root.TryPresent();
        Assert.True(root.Input.Key(UiKey.Tab));
        root.TryPresent();
        var draw = Assert.Single(root.LastPresented!.Value.Commands, d => d.Kind == UiPrimitive.Text);
        Assert.True(draw.TextOffset > 0);
        Assert.True(root.Input.Press(60, 12));
        Assert.Equal(draw.Layout!.Hit(56 + draw.TextOffset, 8), edit.Caret);
        root.Input.Release(60, 12);
        root.Input.Compose("длинная строка");
        root.TryPresent();
        Assert.Equal(95, root.Input.Caret!.Value.X, 4);
        root.Input.Compose(null);
        root.Input.Key(UiKey.Home);
        root.TryPresent();
        Assert.Equal(4, root.Input.Caret!.Value.X, 4);
    }

    [Fact]
    public void ArrowsCrossSoftWrapsWithoutSplittingAnEmoji()
    {
        using var target = SKSurface.Create(new SKImageInfo(100, 200));
        using var host = new SkiaReceiver(() => target);
        using var root = new UiRoot(host, host);
        root.SetViewport(new(100, 200));
        var edit = new UiEditor("A👩‍💻B");
        root.SetContent(UiElement.Create<Box, UiVisual>("field",
            new(new(Width: 6), HitTest: true, Editor: edit, Text: new("", 20, 0xff000000, Wrap: true))));
        root.TryPresent();
        root.Input.Key(UiKey.Tab);
        root.Input.Key(UiKey.Left);
        Assert.Equal(6, edit.Caret);
        root.Input.Key(UiKey.Left, shift: true);
        Assert.Equal(1, edit.Caret);
        Assert.Equal(6, edit.Anchor);
        root.Input.Key(UiKey.Right);
        Assert.Equal(6, edit.Caret);
        root.Input.Key(UiKey.Up);
        Assert.Equal(1, edit.Caret);
        root.Input.Key(UiKey.Home);
        Assert.Equal(1, edit.Caret);
    }

    [Fact]
    public void PointerSelectionAndCandidateFollowScrollingDpiAndWrapping()
    {
        using var target = SKSurface.Create(new SKImageInfo(300, 210));
        using var host = new SkiaReceiver(() => target);
        using var root = new UiRoot(host, host);
        var edit = new UiEditor("A 👩‍💻 B long string");
        UiElement Content(double scroll) => UiElement.Create<Box, UiVisual>("viewport",
            new(new(UiFlow.ScrollColumn), new(Scroll: scroll)),
            UiElement.Create<Box, UiVisual>("field", new(new(Height: 250, Padding: 4), HitTest: true,
                Text: new("", 18, 0xff000000, Wrap: true), Editor: edit)));
        root.SetViewport(new(300, 210, 192));
        root.SetContent(Content(0));
        Assert.True(root.TryPresent());
        var input = root.Input;
        Assert.True(input.Press(9, 10));
        input.Drag(1000, 10);
        input.Release(1000, 10);
        Assert.Equal(0, edit.Anchor);
        Assert.True(edit.Caret > 0);
        input.Key(UiKey.SelectAll);
        input.Compose("候補\n次");
        root.TryPresent();
        var first = input.Caret!.Value;
        Assert.True(first.Y > 8);
        root.SetContent(Content(5));
        root.TryPresent();
        Assert.Equal(first.Y - 10, input.Caret!.Value.Y, 5);
        root.SetViewport(new(300, 210, 144));
        Assert.True(edit.Composing);
        root.TryPresent();
        Assert.Equal((first.Y - 10) * .75, input.Caret!.Value.Y, 4);
        input.Key(UiKey.Escape);
        Assert.Equal("A 👩‍💻 B long string", edit.Value);
    }
}
