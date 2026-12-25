// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using KNE;
using KNE.Graphics.Abstractions;
using KNE.Rendering;
using KNE.Player.UI;
using Kne.GraphicsPrototype.Adapter;
using Xunit;
using Lidara.UI.Core;
using KNE.UI.Adapter;

namespace Kne.GraphicsPrototype.Tests;

public sealed class LidaraTests : IDisposable
{
    private sealed class Part : UiComponent<UiVisual>
    {
        protected override UiVisual Describe() => Parameters;
    }

    [Fact]
    public async Task ReplacedSessionAndRewrittenSlotDiscardLateImages()
    {
        using var browser = new SlotPreviewRequests<string>();
        var late = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = browser.Start("same",_ => late.Task);
        browser.Reset();
        var old = browser.Start("same",_ => Task.FromResult<string?>("old"));
        var latest = browser.Start("same",_ => Task.FromResult<string?>("new"));
        late.SetResult("different project");
        await Task.WhenAll(first,old,latest);
        Assert.Null(browser.Take("same",first));
        Assert.Null(browser.Take("same",old));
        Assert.Null(browser.Take("other",latest));
        Assert.Equal("new",browser.Take("same",latest));
        Assert.Null(browser.Take("same",latest));
        var corrupt = browser.Start("bad",_ => throw new InvalidDataException());
        Assert.Null(await corrupt);
    }

    [Fact]
    public void TranslationKeepsClipAssetAndCancellationOnTheHostSide()
    {
        var drawing = new UiDrawing(new Fonts(), "Segoe UI", "ru");
        using var root = new UiRoot(drawing, drawing);
        root.SetViewport(new(320, 120));
        root.SetContent(UiElement.Create<Part, UiVisual>("clip", new(new(Width: 100, Height: 80), new(5, 6)),
            UiElement.Create<Part, UiVisual>("picture", new(new(Width: 80, Height: 60), new(50, 20),
                Outline: 0xff00ff00, Image: "portrait"))));
        Assert.True(root.TryPresent());
        Assert.Throws<NotSupportedException>(() => drawing.Translate("overlay"));
        var result = drawing.Translate("overlay", image: key => new(key, 7));
        var image = Assert.Single(result, c => c.Paint is Image);
        Assert.Equal(new Asset("portrait", 7), ((Image)image.Paint).Texture);
        Assert.Equal(new Rect(55, 26, 80, 60), image.Bounds);
        Assert.Equal(new Rect(5, 6, 100, 80), image.Clip);
        Assert.Contains(result, c => c.Paint is Rectangle { Stroke: 0xff00ff00, Thickness: 1 });
        using var cancel = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => drawing.Translate("overlay", image: key =>
        {
            cancel.Cancel();
            return new(key, 7);
        }, token: cancel.Token));
    }

    private sealed class Fonts : ITextMetrics
    {
        public TextMetrics Measure(Rect bounds, Text text) =>
            new([new(0, text.Value.Length, text.Size, text.Value.Length * 8,
                text.Size == 28 ? 37.24333333333333 : text.Size * 1.33)], []);
    }

    private sealed class Sink : IDrawingTarget
    {
        public bool Reject;
        public void Present(DrawingFrame frame)
        {
            if (Reject) throw new IOException("lost target");
        }
    }

    private readonly SceneSession session = new();
    private readonly SceneResources resources = RecordTests.Resources(false);
    private readonly SceneTheme theme = RecordTests.Theme();
    private readonly Sink sink = new();
    private readonly LidaraDialogue ui;
    private readonly SceneSurface surface;
    private readonly long generation;
    private static JsonElement Read(int width, string name) => JsonSerializer.Deserialize<JsonElement>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, $"inputs/full/{width}/{name}.json")));

    public LidaraTests()
    {
        resources = resources with { Images = resources.Images.Add("game/night.png", new("night", 4, 3)) };
        ui = new(() => surface?.Dialogue);
        surface = new(session, sink, new Fonts(), ui);
        generation = session.BeginSession();
    }

    public void Dispose()
    {
        surface.Dispose();
        ui.Dispose();
    }

    private async Task Publish(int version = 3, int width = 1280, Func<StorySnapshot, StorySnapshot>? change = null)
    {
        var shot = RecordedScene.Snapshot(Read(width, "session"), version);
        if (change != null) shot = shot with { Story = change(shot.Story) };
        Assert.NotNull(await session.ConfirmAsync(generation, version, new("ru", width, width * 9 / 16),
            _ => Task.FromResult(shot)));
    }

    private PresentedDialogue Present(GameViewport view, double seconds = 0)
    {
        var frame = surface.Prepare(view, TimeSpan.FromSeconds(seconds), theme, resources)!;
        Assert.True(surface.TryPresent(frame));
        return surface.Dialogue!.Value;
    }

    [Fact]
    public async Task StaticDialogueRemainsIdleFor120Ticks()
    {
        await Publish(1);
        using var playback = new ScenePlayback(session, sink, 60, typography: new Fonts(), dialogue: ui);
        GameViewport view = new(1280,720,1,1);
        Assert.True(playback.Render(TimeSpan.Zero, view, theme, resources));
        var layout = ui.Layout;
        var nodes = ui.Statistics;
        Assert.True(layout.Commands > 0);
        // Advance the clock, not the publication. A real time-dependent
        // dialogue would legitimately wake the renderer in this interval.
        for (int i = 1; i <= 120; i++)
            Assert.False(playback.Render(TimeSpan.FromMilliseconds(i * 17), view, theme, resources));
        Assert.Equal(layout, ui.Layout);
        Assert.Equal(nodes, ui.Statistics);
        Assert.Null(playback.Deadline);
    }

    [Fact]
    public void HistoryOpensAtTailAndKeepsSpeakerChoiceAndRollbackOnOneRow()
    {
        using var page = new LidaraPage(new Fonts(),theme.Font,"ru",() => null);
        PageItem list = new("journal","history_list","","Пока нет записей",0,0,600,62,20);
        page.Build("history",[list with { Journal=[
            new(1,"","Intro",false),new(2,"Лея","Да",true,true)] }],theme);
        Assert.Equal(1,page.FirstRow);
        Assert.DoesNotContain(page.Frame.Nodes,n=>n.Key=="journal/1");
        var row = Assert.Single(page.Frame.Nodes,n=>n.Key=="journal/2");
        Assert.Equal("Лея Да\nВыбранный ответ\nОтменено откатом",row.Semantics.Name);
        page.Build("history",[list with { Journal=[] }],theme);
        Assert.Equal(0,page.FirstRow);
        Assert.Contains(page.Frame.Nodes,n=>n.Key=="journal/empty");
        Assert.DoesNotContain(page.Frame.Nodes,n=>n.Key=="journal/2");
    }

    [Fact]
    public async Task MenuHidesDialogueWhileConfirmationKeepsItInert()
    {
        await Publish();
        GameViewport view = new(1280,720,1,1);
        using var page = new LidaraPage(new Fonts(),theme.Font,"ru",() => null);
        var overlay = page.Build("confirmation",GamePages.Confirmation("Выход","Продолжить?","Да","Нет"),theme,"no");
        var prompt = surface.Prepare(view,TimeSpan.Zero,theme,resources with { Modal=overlay })!;
        Assert.True(surface.TryPresent(prompt));
        Assert.Null(surface.Dialogue);
        Assert.Contains(prompt.Commands,c=>c.Layer=="dialogue");
        var menu = surface.Prepare(view,TimeSpan.Zero,theme,resources with { Modal=overlay, HideDialogue=true })!;
        Assert.True(surface.TryPresent(menu));
        Assert.Null(surface.Dialogue);
        Assert.DoesNotContain(menu.Commands,c=>c.Layer=="dialogue");
        Present(view);
        Assert.NotNull(surface.Dialogue);
    }

    [Fact]
    public async Task OnlyTheSubmittedModalMayInvokeAnActionAndItConsumesTheClick()
    {
        await Publish();
        GameViewport view = new(1280,720,1,1);
        var old = Present(view);
        DrawingFrame? shown = null;
        using var page = new LidaraPage(new Fonts(),theme.Font,"ru",() => shown);
        PageItem[] items = [new("option","toggle","animation","Animation",20,20,180,40,16)];
        var commands = page.Build("settings",items,theme,"animation");
        var frame = surface.Prepare(view,TimeSpan.Zero,theme,resources with { Modal = commands })!;
        Assert.Throws<InvalidOperationException>(() => page.Accept(frame,commands));
        Assert.True(surface.TryPresent(frame));
        shown = frame;
        Assert.Empty(surface.Content!.Answers);
        Assert.Null(surface.Dialogue);
        Assert.False(ui.Press(old,300,570));
        page.Accept(frame,commands);
        Assert.Equal("animation",page.Click(frame,48,40));
        Assert.Null(page.Click(frame,48,40));
        Assert.Throws<InvalidOperationException>(() => page.Accept(frame,commands));
        page.Build("settings",items,theme);
        Assert.Throws<InvalidOperationException>(() => page.Accept(frame,commands));
    }

    [Fact]
    public void AuthoredImageFillsClippedBoundsAndReversesOnlyWhenAnimated()
    {
        using var page = new LidaraPage(new Fonts(),theme.Font,"ru",() => null);
        PageItem[] items = [new("sky","image","","",100,80,120,60,16,.5)
            { Image="game/night.png", Motion=new(20,0,1,.4,.08,true) }];
        Assert.Throws<NotSupportedException>(() => page.Build("intro",items,theme));
        Draw At(int ms,bool animate = true) => Assert.Single(page.Build("intro",items,theme with { Animate=animate },
            elapsed:TimeSpan.FromMilliseconds(ms),resources:resources), c => c.Paint is Image);
        var delayed = At(100);
        Assert.Equal(new Rect(120,80,120,60),delayed.Clip);
        Assert.Equal(new Rect(120,65,120,90),delayed.Bounds);
        Assert.Equal(.5,delayed.GroupOpacity);
        Assert.Equal(110,At(400).Bounds.X,6);
        Assert.Equal(100,At(600).Bounds.X,6);
        Assert.Equal(delayed.Bounds,At(1000).Bounds);
        Assert.Equal(100,At(100,false).Bounds.X);
    }

    [Fact]
    public async Task ModalKeyboardUsesOnlyTheVisiblePageAndDefaultsToDenial()
    {
        await Publish();
        GameViewport view = new(1280,720,1,1);
        DrawingFrame? shown = null;
        using var page = new LidaraPage(new Fonts(),theme.Font,"ru",() => shown);
        DrawingFrame Show(string name,PageItem[] items,string focus)
        {
            var commands = page.Build(name,items,theme,focus);
            var frame = surface.Prepare(view,TimeSpan.Zero,theme,resources with { Modal = commands })!;
            Assert.True(surface.TryPresent(frame));
            shown = frame;
            page.Accept(frame,commands);
            return frame;
        }

        var prompt = GamePages.Confirmation("Access","Allow?","Yes","No");
        var first = Show("permission",prompt,"no");
        Assert.Equal("no",page.Key(first,UiKey.Enter));
        Assert.Null(page.Key(first,UiKey.Enter));
        var second = Show("permission",prompt,"no");
        Assert.Null(page.Key(first,UiKey.Escape));
        Assert.Null(page.Key(second,UiKey.Escape,repeat:true));
        Assert.Equal("no",page.Key(second,UiKey.Escape));

        var volume = Show("settings",[new("music","slider","music_volume","Music",20,20,600,56,16)
            { Value=.98 }],"music_volume");
        Assert.Equal("music_volume",page.Key(volume,UiKey.Right));
        Assert.Equal(1d,page.SliderValue);
        Assert.Null(page.Key(volume,UiKey.Left));
    }

    [Fact]
    public async Task InputDraftSurvivesFeedbackButNotAnotherOccurrence()
    {
        GameViewport view = new(1280,720,1,1);
        var config = new TextInputSettings { IsPassword = true, InputMask = "00-00", MaximumLength = 5,
            BranchOnResult = true, HasCancelOutput = true, IgnoreEscape = true };
        async Task Field(int version, int occurrence, string feedback = "")
        {
            var story = new StorySnapshot("input", "", "Code", []) { Input = config, InputFeedback = feedback, PresentationId = occurrence };
            var state = new RuntimeSnapshot(new("Test",1280,720,"#21162F"),story,SceneSnapshot.Empty);
            Assert.NotNull(await session.ConfirmAsync(generation,version,new("ru",1280,720),_ => Task.FromResult(state)));
        }
        await Field(1,1);
        var old = Present(view);
        Assert.True(ui.Insert(old,"x12"));
        var typing = Present(view);
        Assert.NotEqual(old.Revision,typing.Revision);
        Assert.Null(ui.Submit(old));
        Assert.Equal(new SessionCommand.Submit("12"),ui.Submit(typing));
        Assert.Null(ui.Submit(typing));
        await Field(2,1,"Again");
        var retry = Present(view);
        Assert.Null(ui.Submit(retry,escape:true));
        Assert.True(ui.Insert(retry,"345"));
        Assert.Equal(new SessionCommand.Submit("12-34"),ui.Submit(Present(view)));
        await Field(3,2);
        Assert.Equal(new SessionCommand.Submit(""),ui.Submit(Present(view)));
        await Field(4,3);
        Assert.Equal(new SessionCommand.Submit("",true),ui.Submit(Present(view),cancel:true));
    }

    [Theory]
    [InlineData(1280)]
    [InlineData(960)]
    public async Task RecordedWpfPlacementAndFooterClip(int width)
    {
        await Publish(width: width);
        var scene = Read(width, "scene");
        var layers = scene.GetProperty("frames")[2].GetProperty("layers");
        double dpi = scene.GetProperty("dpi")[1].GetDouble() / 96;
        var current = Present(new(width, width * 9 / 16, dpi, dpi));
        foreach (var (key, source) in new[] { ("panel","DialoguePanel"), ("body","DialogueText"),
            ("answer-1","choice1"), ("answer-2","choice2"), ("footer-5","PauseButton") })
        {
            var bounds = ui.Frame!.Value.Nodes.Single(n => n.Key == key).Bounds;
            var expected = layers.EnumerateArray().Single(l => l.GetProperty("id").GetString() == source)
                .GetProperty("rect").Deserialize<double[]>()!;
            Assert.Equal(expected[0], bounds.X, 5);
            Assert.Equal(expected[1], bounds.Y, 5);
            Assert.Equal(expected[2], bounds.Width, 5);
            Assert.Equal(expected[3], bounds.Height, 5);
        }
        var second = surface.Content!.Answers[1].Bounds;
        Assert.Equal(643.54, second.Y + second.Height, 6);
        double scale = width / 1280d * dpi;
        Assert.False(ui.Press(current, 320 * scale, 645 * scale));
        Assert.True(ui.Press(current, 320 * scale, 643 * scale));
        Assert.Null(ui.Release(current, 320 * scale, 645 * scale));
    }

    [Theory]
    [InlineData(1898, 1024)]
    [InlineData(938, 664)]
    public async Task InlineChoiceCanSkipLockedAnswerAndSubmitThirdOnce(int width, int height)
    {
        var choice = new StorySnapshot("choice", "", "Куда пойти?", ["", "К реке", "В лес"])
        {
            PresentationId = 7, ChoicePlacement = ChoicePlacement.Dialogue,
            ChoiceTimer = new(10, 10, "numeric"),
            ChoiceOptions = [new("", true), new("К реке", false), new("В лес", true)]
        };
        await Publish(1, change: _ => choice);
        // Exercise both the compact C theme and the exact RecordedPages
        // panel. A completely clipped row must never be invoked blindly.
        var viewport = new GameViewport(width, height, 1.5, 1.5);
        var compact = Present(viewport);
        var last = ui.Frame!.Value.Nodes.Single(n => n.Key == "answer-3");
        var footer = ui.Frame.Value.Nodes.Single(n => n.Key == "footer-5").Bounds;
        Assert.True(last.Visible.Height < last.Bounds.Height);
        Assert.Null(ui.Key(compact, UiKey.Tab));
        Assert.Null(ui.Key(compact, UiKey.Enter));
        compact = Present(viewport);
        last = ui.Frame.Value.Nodes.Single(n => n.Key == "answer-3");
        Assert.Equal(last.Id, ui.Focused);
        Assert.Equal(last.Bounds.Height, last.Visible.Height, 6);
        Assert.Equal(footer, ui.Frame.Value.Nodes.Single(n => n.Key == "footer-5").Bounds);
        await Publish(3, change: _ => choice with { PresentationId = 8 });
        var style = theme with { Backdrop = null, Height = 240, Margin = 28, Padding = 24, FontSize = 24 };
        PresentedDialogue Refresh()
        {
            var next = surface.Prepare(viewport, TimeSpan.Zero, style, resources)!;
            Assert.True(surface.TryPresent(next));
            return surface.Dialogue!.Value;
        }
        var frame = Refresh();
        var third = ui.Frame!.Value.Nodes.Single(n => n.Key == "answer-3");
        Assert.True(third.Visible.Height < third.Bounds.Height);
        long Answer(int i) => ui.Frame!.Value.Nodes.Single(n => n.Key == $"answer-{i}").Id;
        Assert.Equal(Answer(1), ui.Focused);
        Assert.Null(ui.Key(frame, UiKey.Tab));
        // Use the newly accepted frame after each focus change. A clipped
        // caption cannot by itself prove or disprove keyboard access.
        frame = Refresh();
        Assert.Equal(Answer(3), ui.Focused);
        third = ui.Frame.Value.Nodes.Single(n => n.Key == "answer-3");
        Assert.Equal(third.Bounds.Height, third.Visible.Height, 6);
        Assert.Null(ui.Key(frame, UiKey.Tab, shift: true));
        frame = Refresh();
        Assert.Equal(Answer(1), ui.Focused);
        Assert.Null(ui.Key(frame, UiKey.Tab));
        frame = Refresh();
        Assert.Equal(new SessionCommand.Choose(3), ui.Key(frame, UiKey.Enter));
        Assert.Null(ui.Key(frame, UiKey.Enter));
    }

    [Fact]
    public async Task ReconcileWithinSessionButDetachOnRestart()
    {
        await Publish(1);
        var viewport = new GameViewport(1280,720,1,1);
        Present(viewport);
        var before = ui.Statistics;
        long panel = ui.Frame!.Value.Nodes.Single(n => n.Key == "panel").Id;
        await Publish(2);
        Present(viewport);
        Assert.True(ui.Statistics.Reused > before.Reused);
        Assert.Equal(panel, ui.Frame.Value.Nodes.Single(n => n.Key == "panel").Id);
        long next = session.BeginSession();
        var shot = RecordedScene.Snapshot(Read(1280, "session"), 1);
        Assert.NotNull(await session.ConfirmAsync(next, 1, new("ru",1280,720), _ => Task.FromResult(shot)));
        Present(viewport);
        Assert.NotEqual(panel, ui.Frame.Value.Nodes.Single(n => n.Key == "panel").Id);
        Assert.True(ui.Statistics.Detached >= before.Created);
    }

    [Theory]
    [InlineData(1280,720,1)]
    [InlineData(640,480,1.5)]
    public async Task WheelScrollIsLocalAndInvalidatesPress(int width,int height,double dpi)
    {
        var story = new StorySnapshot("choice","","Куда пойти?",["", "Б", "В", "Г", "Д"])
            { ChoicePlacement = ChoicePlacement.Dialogue, PresentationId = 7 };
        await Publish(1,change:_ => story);
        var view = new GameViewport(width,height,dpi,dpi);
        var original = Present(view);
        UiNode Node(string key) => ui.Frame!.Value.Nodes.Single(n => n.Key == key);
        var point = original.Projection.Pixels(surface.Content!.Answers[0].Bounds);
        double x = point.X + 3, y = point.Y + 3;
        Assert.False(ui.Scroll(original,0,0,1));
        Assert.True(ui.Press(original,x,y));
        Assert.True(ui.Scroll(original,x,y,int.MaxValue));
        var moved = Present(view);
        Assert.False(ui.Scroll(original,x,y,-1));
        Assert.True(Node("body").Visible.IsEmpty);
        Assert.Equal(Node("answer-5").Bounds.Height, Node("answer-5").Visible.Height, 6);
        Assert.Null(ui.Release(moved,x,y));
        Assert.False(ui.Scroll(moved,x,y,1));
        await Publish(2,change:_ => story with { ChoiceTimer=new(5,4,"bar") });
        var tick = Present(view);
        Assert.True(Node("body").Visible.IsEmpty);
        Assert.True(ui.Scroll(tick,x,y,int.MinValue));
        var top = Present(view);
        Assert.False(Node("body").Visible.IsEmpty);
        Assert.True(ui.Scroll(top,x,y,2));
        Present(view);
        await Publish(3,change:_ => story with { PresentationId=8 });
        Present(view);
        Assert.Equal(0,Node("scroll").Semantics.Scroll!.Value.First);
        Assert.Equal(Node("answer-1").Id,ui.Focused);
        var again = surface.Dialogue!.Value;
        Assert.True(ui.Scroll(again,x,y,4));
        var end = Present(view);
        var last = end.Projection.Pixels(surface.Content!.Answers[4].Bounds);
        Assert.True(ui.Press(end,last.X+4,last.Y+4));
        Assert.Equal(new SessionCommand.Choose(5), ui.Release(end,last.X+4,last.Y+4));
    }

    [Fact]
    public async Task AnswerTextUsesDisplayDpiInsideTheSameViewportAsTheRoundedFrame()
    {
        await Publish();
        Present(new(1280, 720, 1.5, 1.5));
        var commands = surface.Content!.Commands;
        var buttons = commands.Where(c => c.Paint is Rectangle { SnapToPixels: true }).ToArray();
        Assert.Equal(2, buttons.Length);
        Assert.Equal(185, buttons[0].Clip.X);
        Assert.Equal(910, buttons[0].Clip.Width);
        var border = Assert.IsType<Rectangle>(buttons[1].Paint);
        Assert.Equal(2d / 1.5, border.Thickness, 6);
        Assert.Equal(7.5, border.FillRadius);
        var labels = commands.Select(c => c.Paint).OfType<Text>().Where(t => t.DisplayScale > 0).ToArray();
        Assert.Equal(2, labels.Length);
        Assert.All(labels, t =>
        {
            Assert.Equal(1.5, t.DisplayScale);
            Assert.Equal(buttons[0].Clip.X, t.ViewportLeft);
        });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2)]
    public async Task HitsUseTheSubmittedProjectionAndSurviveTimerTicks(double dpi)
    {
        await Publish(change: s => s with { ChoiceTimer = new(10, 10, "bar") });
        var view = new GameViewport(640, 480, dpi, dpi);
        var frame = Present(view);
        var rect = frame.Projection.Pixels(surface.Content!.Answers[1].Bounds);
        double x = rect.X + .01, y = rect.Y + .01;
        Assert.False(ui.Press(frame, x, -1));
        Assert.False(ui.Press(frame, x, 12));
        Assert.False(ui.Press(frame, rect.X - .01, y));
        Assert.False(ui.Press(frame, rect.X + rect.Width, y));
        Assert.False(ui.Press(frame, x, rect.Y - .01));
        Assert.False(ui.Press(frame, x, rect.Y + rect.Height + .01));
        Assert.True(ui.Press(frame, x, y));
        var tick = Present(view, 1);
        Assert.NotEqual(frame.Id, tick.Id);
        Assert.Equal(new SessionCommand.Choose(2), ui.Release(tick, x, y));
        Assert.Null(ui.Release(tick, x, y));
        Assert.False(ui.Press(tick, x, y));
    }

    [Theory]
    [InlineData(1280)]
    [InlineData(640)]
    public async Task TimedChoiceMatchesTheIndependentWindowRecording(int size)
    {
        var path = Path.Combine(AppContext.BaseDirectory, $"inputs/ui/{size}/events.jsonl");
        var entry = File.ReadLines(path).Select(line => JsonSerializer.Deserialize<JsonElement>(line))
            .Single(e => e.GetProperty("action").GetString() == "choice");
        var buttons = entry.GetProperty("controls").EnumerateArray()
            .Where(c => c.GetProperty("key").GetString()!.StartsWith("answer-")).ToArray();
        Assert.Equal(3, buttons.Length);
        await Publish(change: s => s with { ChoicePlacement = ChoicePlacement.AboveCenter,
            ChoiceTimer = new(10,10,"numeric"), Text = "Куда пойти?",
            Options = ["", "К реке", "В лес"], ChoiceOptions = [new("",true), new("К реке",false), new("В лес",true)] });
        // In this recording the history button owns keyboard focus.
        SceneSurface? local = null;
        using var candidate = new LidaraDialogue(() => local?.Dialogue, focusFirst: false);
        using var output = local = new SceneSurface(session, sink, new Fonts(), candidate);
        var pixels = entry.GetProperty("pixels");
        const double dpi = 1.5;
        var view = new GameViewport(pixels[0].GetDouble() / dpi, pixels[1].GetDouble() / dpi, dpi, dpi);
        var frame = output.Prepare(view, default, theme, resources)!;
        Assert.True(output.TryPresent(frame));
        var accepted = output.Dialogue!.Value;
        for (int i = 0; i < buttons.Length; i++)
        {
            var expected = buttons[i].GetProperty("rect").Deserialize<double[]>()!;
            var r = accepted.Projection.Pixels(output.Content!.Answers[i].Bounds);
            double[] actual = [r.X, r.Y, r.Width, r.Height];
            for (int j = 0; j < 4; j++)
                Assert.InRange(Math.Abs(actual[j] / dpi - expected[j]), 0, .001);
            Assert.Equal(buttons[i].GetProperty("centerHit").GetBoolean(),
                candidate.Press(accepted, r.X + r.Width / 2, r.Y + r.Height / 2));
        }
    }

    [Fact]
    public async Task ImeEnterDoesNotSubmitTwiceOrExposeThePassword()
    {
        var story = new StorySnapshot("input","","Имя",[]) { Input = new() { IsPassword=true, MaximumLength=4 } };
        var snapshot = new RuntimeSnapshot(new("C",1280,720,"#000000"),story,SceneSnapshot.Empty);
        await session.ConfirmAsync(generation,1,new("ru",1280,720),_ => Task.FromResult(snapshot));
        GameViewport view = new(1280,720,1,1);
        var edit = Present(view);
        Assert.True(ui.ComposeInput(edit,"тайна"));
        Assert.Null(ui.Key(edit,UiKey.Enter));
        Assert.True(ui.Insert(edit,"тайна"));
        var committed = Present(view);
        Assert.DoesNotContain("тайн",string.Join("",surface.Content!.Commands.Select(d => (d.Paint as Text)?.Value)));
        Assert.Null(ui.Key(committed,UiKey.Enter,repeat:true));
        Assert.Equal(new SessionCommand.Submit("тайн"),ui.Key(committed,UiKey.Enter));
        Assert.Null(ui.Key(committed,UiKey.Enter));
    }

    [Theory]
    [InlineData(ChoiceTextAlignment.Left)]
    [InlineData(ChoiceTextAlignment.Center)]
    [InlineData(ChoiceTextAlignment.Right)]
    [InlineData(ChoiceTextAlignment.Justify)]
    public async Task FiveItemsKeepTheLastSourceIndexAndAlignment(ChoiceTextAlignment alignment)
    {
        await Publish(change:s => s with { ChoicePlacement=ChoicePlacement.AboveCenter, ChoiceTextAlignment=alignment,
            Options=["a","b","c","d","last"],ChoiceOptions=null });
        var frame = Present(new(1280,720,1,1));
        var last = surface.Content!.Answers[4].Bounds;
        var label = Assert.Single(surface.Content.Commands,d => d.Paint is Text { Value:"last" });
        Assert.Equal(alignment.ToString(),((Text)label.Paint).Alignment.ToString());
        Assert.True(ui.Press(frame,last.X+12,last.Y+12));
        Assert.Equal(new SessionCommand.Choose(5),ui.Release(frame,last.X+12,last.Y+12));
    }

    [Fact]
    public async Task LockedAndEmptyAnswersKeepTheirIndicesAboveThePanel()
    {
        await Publish(change: s => s with { ChoicePlacement = ChoicePlacement.AboveCenter,
            ChoiceOptions = [new("locked", false), new("", true)], Options = ["locked", ""] });
        var frame = Present(new(1280,720,1,1));
        var answers = surface.Content!.Answers;
        Assert.Empty(answers[1].Option.Text);
        Assert.True(answers[1].Bounds.Y < 360);
        Assert.False(ui.Press(frame, 640, answers[0].Bounds.Y + 1));
        double y = answers[1].Bounds.Y + 1;
        Assert.True(ui.Press(frame, 640, y));
        Assert.Equal(new SessionCommand.Choose(2), ui.Release(frame, 640, y));
    }

    [Fact]
    public async Task UnsubmittedFailedHiddenAndSupersededFramesCannotChoose()
    {
        await Publish();
        var view = new GameViewport(1280, 720, 1, 1);
        var stale = surface.Prepare(view, default, theme, resources)!;
        Assert.Null(surface.Dialogue);
        var current = Present(view);
        Assert.False(surface.TryPresent(stale));
        Assert.True(ui.Press(current, 300, 570));
        sink.Reject = true;
        Assert.Throws<IOException>(() => Present(view));
        Assert.Null(surface.Dialogue);
        sink.Reject = false;
        Assert.Null(ui.Release(Present(view), 300, 570));
        Assert.Null(surface.Prepare(default, default, theme, resources));
        Assert.Null(surface.Dialogue);
        current = Present(view);
        Assert.True(ui.Press(current, 300, 570));
        await Publish(4);
        Assert.Null(surface.Dialogue);
        Assert.Null(ui.Release(current, 300, 570));
        surface.Dispose();
        Assert.Null(surface.Dialogue);
    }
}
