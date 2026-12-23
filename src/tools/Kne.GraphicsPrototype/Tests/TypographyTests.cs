// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Backends;
using KNE.Rendering;
using Xunit;

namespace Kne.GraphicsPrototype.Tests;

public sealed class TypographyTests
{
    private static readonly Rect Stage = new(0, 0, 1280, 720);
    private sealed class FixedLines : ITextMetrics
    {
        internal int Calls;
        public TextMetrics Measure(Rect bounds, Text text)
        {
            Calls++;
            return new([new(0, 2, 22, 44, 32), new(2, 2, 54, 44, 32)],
                [new(0, 1, 0, new(0, 0, 22, 32)), new(1, 1, 0, new(22, 0, 22, 32)), new(2, 2, 1, new(0, 32, 44, 32))]);
        }
    }

    [Fact]
    public async Task HostActionsUseOriginalIndicesAndOnlyVisibleClusters()
    {
        var story = new StorySnapshot("dialogue", "", "{tooltip=tip}AB{/tooltip}{link=https://example.org}e\u0301{/link}", [])
        { VisiblePrefix = 2 };
        var session = new SceneSession();
        var snapshot = new RuntimeSnapshot(new("C", 1280, 720, "#000000"), story, SceneSnapshot.Empty);
        await session.ConfirmAsync(session.BeginSession(), 1, new("ru", 1280, 720), _ => Task.FromResult(snapshot));
        var provider = new FixedLines();
        using var surface = new SceneSurface(session, new Recorder(), provider);
        var theme = new SceneTheme();
        var view = new GameViewport(960, 600, 1.5, 1.5);
        var frame = surface.Prepare(view, default, theme, SceneResources.Empty)!;
        surface.Prepare(view, TimeSpan.FromSeconds(1), theme, SceneResources.Empty);
        Assert.Equal(1, provider.Calls);
        var content = surface.Content!;
        var label = frame.Commands.Single(c => c.Paint is Text);
        Assert.Equal(64, label.Bounds.Height);
        var text = Assert.IsType<Text>(label.Paint);
        Assert.Equal("ABe\u0301", text.Value);
        Assert.Equal(2, text.Length);
        var area = frame.Projection.Pixels(label.Bounds);
        Assert.Equal("tip", content.TargetAt(frame, provider, area.X + 5, area.Y + 5)!.Tooltip);
        Assert.Null(content.TargetAt(frame, provider, area.X + 5, area.Y + 45));
        var full = frame.WithCommands(frame.Commands.Replace(label, label with { Paint = text with { Start = 2, Length = 2 } }));
        Assert.Null(content.TargetAt(full, provider, area.X + 5, area.Y + 5));
        Assert.Equal("https://example.org", content.TargetAt(full, provider, area.X + 5, area.Y + 45)!.Link);
    }

    [Fact]
    public async Task ParagraphAndRunStylesAreTransferredWithoutNativeHandles()
    {
        var session = new SceneSession();
        var story = new StorySnapshot("dialogue", "", "{lh=150}{ml=20}{indent=10}{ls=3}{mono}abc{/mono}{/ls}{/indent}{/ml}{/lh}", []);
        await session.ConfirmAsync(session.BeginSession(), 1, new("ru", 1280, 720), _ => Task.FromResult(
            new RuntimeSnapshot(new("C", 1280, 720, "#000000"), story, SceneSnapshot.Empty)));
        using var surface = new SceneSurface(session, new Recorder());
        var frame = surface.Prepare(new(1280, 720, 1, 1), default, new(), SceneResources.Empty)!;
        var label = Assert.Single(frame.Commands.Select(c => c.Paint).OfType<Text>());
        Assert.Equal(150, label.LineHeight);
        Assert.Equal(10, label.Indent);
        Assert.Equal(20, label.Left);
        Assert.Equal(3, Assert.Single(label.Spans).Spacing);
        Assert.Equal("Consolas", label.Spans[0].Family);
    }

    [Fact]
    public void InvalidLineAndGlyphIntervalsAreRejectedBeforeDrawing()
    {
        var label = new Text("A", "Segoe UI", "ru", 12, 400, 0xFFFFFFFF, []);
        void Invalid(Text text) => Assert.Throws<InvalidDataException>(() =>
            FramePlan.Compose([new(Stage, Stage, text)], ResourceTable.Empty));
        Invalid(label with { LineHeight = 0 });
        Invalid(label with { Right = double.PositiveInfinity });
        Invalid(label with { Spans = [new TextSpan(0, 1, 400, false, 12, 0) { Spacing = double.NaN }] });
    }

    [Fact]
    public void FilterRetainsOverlayAndRejectsUnsupportedChains()
    {
        Asset negative = new("negative", 1);
        var table = ResourceTable.Empty with { Revision = 1, Programs = [negative] };
        Draw fill = new(Stage, Stage, new Rectangle(0xFF112233));
        Draw filter = new(Stage, Stage, new ApplyProgram(negative, "invertScene", "scene", [], [], false), Blend: BlendMode.Replace);
        DrawingFrame Make(params Draw[] commands) => new(default, new(0, 0, 1, 1), default, FramePlan.Compose([.. commands], table))
        { Width = 1280, Height = 720 };
        Assert.Equal(3, ControlPass.Mode(Make(fill, filter, fill), true, out int end));
        Assert.Equal(1, end);
        Assert.Throws<NotSupportedException>(() => ControlPass.Mode(Make(fill, filter, fill), false, out _));
        Assert.Throws<NotSupportedException>(() => ControlPass.Mode(Make(fill, filter, filter), true, out _));
    }
}
