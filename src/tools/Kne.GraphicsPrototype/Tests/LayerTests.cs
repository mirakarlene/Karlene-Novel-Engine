// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using KNE.Graphics.Abstractions;
using KNE.Rendering;
using Xunit;

namespace Kne.GraphicsPrototype.Tests;

public sealed class LayerTests
{
    private static readonly GameViewport Full = new(1280,720,1,1);
    private static readonly SceneTheme Theme = new(320);
    private static readonly SceneResources Assets = SceneResources.Empty with
    {
        Revision = 1, Images = SceneResources.Empty.Images.Add("actor", new("actor",4,4))
    };
    private static readonly SceneSnapshot Actor = SceneSnapshot.Empty with
    {
        Character = "actor", Position = "right", CharacterMotion = new(160,0,1,1)
    };

    private static async Task Publish(SceneSession session, long id, long version, SceneSnapshot scene)
    {
        await session.ConfirmAsync(id, version, new("ru",1280,720), _ =>
            Task.FromResult(new RuntimeSnapshot(new("C",1280,720,"#123456"),new("idle","","",[]),scene)));
    }

    [Fact]
    public async Task SeekClockwiseRotationAndClipBeforeInverseProjection()
    {
        var session = new SceneSession();
        await Publish(session,session.BeginSession(),1,Actor with
        {
            CharacterAnimation = new("rotate",1,180,1), Flash = new("#FFFFFF",1,1),
            Title = "Title", Watermark = new("Mark","bottom-right",.7), GlobalTimer = new(true,"mm:ss:fff",.1)
        });
        using var surface = new SceneSurface(session,new Recorder());
        DrawingFrame Seek(double seconds) => surface.Prepare(new(960,600,1.5,1.5),TimeSpan.Zero,Theme,Assets,
            motion: new(new(),new(),new(),TimeSpan.FromSeconds(seconds)))!;
        var half = Seek(.5);
        Assert.Equal(["base","sprite","title","flash","watermark","timer"],half.Commands.Select(c => c.Layer));
        var sprite = half.Commands[1];
        Assert.Equal(new Rect(1040,400,320,320),sprite.Bounds);
        Assert.Equal(90,Assert.IsType<Image>(sprite.Paint).Angle);
        var p = half.Projection;
        var point = sprite.Hit(p,p.Left+1120*p.ScaleX,p.Top+480*p.ScaleY)!.Value;
        Assert.Equal(.25,point.U,6);
        Assert.Equal(.75,point.V,6);
        Assert.Null(sprite.Hit(p,p.Left+1280*p.ScaleX,p.Top+480*p.ScaleY));
        Assert.Equal(.5,half.Commands[3].Opacity);
        Assert.Equal(.7,half.Commands[4].Opacity);
        Assert.Equal("00:00:400",Assert.IsType<Text>(half.Commands[5].Paint).Value);
        Assert.Equal(0,Seek(1).Commands[3].Opacity);
        Assert.Equal(half.Commands.ToArray(),Seek(.5).Commands.ToArray());
        var pose = half.Plan.WithCommands(half.Commands.SetItem(1,sprite with { Bounds = new(0,0,320,320) }));
        Assert.True(pose.Textures == half.Plan.Textures && pose.Passes == half.Plan.Passes);
        Assert.Throws<InvalidDataException>(() => pose.WithCommands(pose.Commands.SetItem(1,sprite with { Opacity=double.NaN })));
        Assert.Throws<InvalidDataException>(() => pose.WithCommands(pose.Commands.SetItem(1,sprite with { Paint=new Image(new("stale",99)) })));
    }

    [Fact]
    public async Task TwoWindowsPauseAndFinishWithoutReplayingTheCommand()
    {
        var session = new SceneSession();
        long id = session.BeginSession();
        await Publish(session,id,1,Actor);
        var target = new Recorder();
        using var a = new ScenePlayback(session,target,60);
        using var b = new ScenePlayback(session,new Recorder(),30);
        bool Tick(ScenePlayback window,int ms,bool pause=false) =>
            window.Render(TimeSpan.FromMilliseconds(ms),Full,Theme,Assets,pause);
        Assert.True(Tick(a,0));
        Assert.True(Tick(b,0));
        Assert.False(Tick(a,10));
        Assert.True(Tick(a,20));
        Assert.Equal(FrameChange.Time,a.Changes);
        Assert.False(Tick(b,20));
        Assert.True(Tick(b,100,true));
        Assert.Null(b.Deadline);
        Assert.True(Tick(a,500));
        Assert.False(Tick(b,500,true));
        Assert.Equal(100,b.PlayTime.TotalMilliseconds);
        Assert.True(Tick(b,500));
        Assert.Equal(100,b.PlayTime.TotalMilliseconds);
        Assert.Equal(1040,target.Frames[^1].Commands[1].Bounds.X);
        await Publish(session,id,2,Actor with { Title = "new" });
        Assert.True(Tick(a,750));
        Assert.Equal(1110,target.Frames[^1].Commands[1].Bounds.X);
        Assert.True(Tick(a,1000));
        Assert.Null(a.Deadline);
        Assert.Equal(1120,target.Frames[^1].Commands[1].Bounds.X);
        for (int i=1;i<=120;i++) Assert.False(Tick(a,1000+17*i));
        Assert.True(a.Render(TimeSpan.FromSeconds(4),new(960,540,1,1),Theme,Assets));
        Assert.Equal(FrameChange.Geometry,a.Changes);
        Assert.Single(target.Frames.SelectMany(f => f.Plan.Textures).Distinct());
        Assert.Equal(100,b.PlayTime.TotalMilliseconds);
    }

    [Fact]
    public async Task InterruptedMotionStartsAtCurrentPoseAndRestoresWithoutCatchUp()
    {
        var session = new SceneSession();
        long id = session.BeginSession();
        await Publish(session,id,1,Actor);
        var target = new Recorder();
        using var player = new ScenePlayback(session,target,60);
        Assert.True(player.Render(default,Full,Theme,Assets));
        await Publish(session,id,2,Actor with { CharacterMotion = new(-80,0,1,2) });
        Assert.True(player.Render(TimeSpan.FromSeconds(.5),Full,Theme,Assets));
        Assert.Equal(1040,target.Frames[^1].Commands[1].Bounds.X);
        Assert.False(player.Render(TimeSpan.FromSeconds(1),new(0,0,1,1),Theme,Assets));
        Assert.True(player.Render(TimeSpan.FromSeconds(20),Full,Theme,Assets));
        Assert.Equal(960,target.Frames[^1].Commands[1].Bounds.X);
        Assert.True(player.Render(TimeSpan.FromSeconds(21),Full,Theme,Assets));
        Assert.Equal(880,target.Frames[^1].Commands[1].Bounds.X);
    }

    [Theory]
    [InlineData("bar")]
    [InlineData("numeric")]
    public async Task CountdownIsOnlyAProjectionAndTheThemeImageReplacesThePattern(string display)
    {
        var session = new SceneSession();
        long id = session.BeginSession();
        var story = new StorySnapshot("choice","","Pick",["one","two"]) { ChoiceTimer=new(4,3,display) };
        var state = Actor with { GlobalTimer=new(true,"hh:mm:ss",0) };
        var snapshot = new RuntimeSnapshot(new("C",1280,720,"#123456"),story,state);
        await session.ConfirmAsync(id,1,new("ru",1280,720),_=>Task.FromResult(snapshot));
        var target = new Recorder();
        using var player = new ScenePlayback(session,target,60,TimeSpan.FromHours(2));
        var theme = Theme with { BackgroundImage="actor", Backdrop=new(PatternKind.Grid,0xFFFFFFFF,10,1) };
        Assert.True(player.Render(default,Full,theme,Assets));
        var start = target.Frames.Single().Commands;
        Assert.Equal("theme",start[1].Layer);
        Assert.Equal(960,start[2].Bounds.X);
        Assert.Equal("02:00:00",Assert.IsType<Text>(start[^1].Paint).Value);
        Assert.True(player.Render(TimeSpan.FromSeconds(1),Full,theme,Assets));
        var countdown = target.Frames[^1].Commands[^2];
        Assert.Equal("choice-timer",countdown.Layer);
        if (display == "bar") Assert.Equal(606,countdown.Bounds.Width);
        else Assert.Equal("2.0 с",Assert.IsType<Text>(countdown.Paint).Value);
        Assert.True(player.Render(TimeSpan.FromSeconds(4),Full,theme,Assets));
        Assert.Same(snapshot,session.Current!.Snapshot);
        Assert.Equal(3,session.Current.Snapshot.Story.ChoiceTimer!.RemainingSeconds);
    }

    [Theory]
    [InlineData("pulse",480,1)]
    [InlineData("fade_in",320,.25)]
    [InlineData("fade_out",320,.75)]
    public async Task IndependentChannelsAndExplicitClear(string effect,double width,double opacity)
    {
        var session = new SceneSession();
        long id = session.BeginSession();
        var scene = Actor with
        {
            Background = "actor", BackgroundMotion = new(-80,20,1), CharacterAnimation = new(effect,1,2),
            Shake = new(20,1,1), Flash = new("#FFFFFF",1,1)
        };
        var style = Theme with { Backdrop = new(PatternKind.Dots,0xFFFFFFFF,10,1), PostProcessing = false };
        await Publish(session,id,1,scene);
        using var surface = new SceneSurface(session,new Recorder());
        DrawingFrame Sample(SceneTheme t) => surface.Prepare(Full,default,t,Assets,
            motion: new(new(),new(),new(),TimeSpan.FromSeconds(.25)))!;
        var frame = Sample(style);
        Assert.Equal(1d/48,Assert.IsType<Pattern>(frame.Commands[1].Paint).Phase);
        Assert.Equal(-5,frame.Commands[2].Bounds.X);
        Assert.Equal(width,frame.Commands[3].Bounds.Width);
        Assert.Equal(opacity,frame.Commands[3].Opacity);
        Assert.Equal(0,frame.Commands[4].Opacity);
        Assert.Equal(20,Math.Abs(Sample(style with { PostProcessing=true }).Commands[0].Bounds.X));
        Assert.Equal(-80,Sample(style with { Animate=false }).Commands[2].Bounds.X);
        await Publish(session,id,2,scene with { BackgroundsCleared=true });
        Assert.Equal(["sprite","flash"],Sample(style).Commands.Select(c=>c.Layer));
    }
}
