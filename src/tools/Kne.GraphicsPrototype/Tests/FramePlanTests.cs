// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Backends;
using KNE;
using KNE.Rendering;
using Kne.GraphicsPrototype.Adapter;
using Xunit;

namespace Kne.GraphicsPrototype.Tests;

public sealed class FramePlanTests
{
    private static readonly Rect Stage = new(0,0,1280,720);
    private static readonly Draw Fill = new(Stage,Stage,new Rectangle(0x80FF0000));
    private static readonly RenderTarget First = new(0,default);
    private static readonly RenderTarget Last = new(1,default);
    private static readonly Asset Mask = new("noise",3,"sample","half");
    private static readonly Asset Shader = new("fog",3,"sample");
    private static readonly ResourceTable Catalog = new("sample",3,
        ImmutableDictionary<Asset,TextureRequest>.Empty.Add(Mask,new(Mask,64,32,default)),[Shader]);
    private static readonly Draw Effect = new(Stage,Stage,new ApplyProgram(Shader,"fog","image",
        [new("mask",Mask)], [new("strength",[.25])],true),Blend:BlendMode.Replace);
    private static readonly GameViewport View = new(1280,720,1,1);

    [Fact]
    public void FractionalSpriteKeepsOriginalSamplingRectangleAndCoversBothEdgePixels()
    {
        Draw sprite = new(new(1.75,2.25,8.5,4.5),Stage,new Image(Mask),Layer:"sprite");
        Assert.True(SceneQuad.Project(sprite,new(0,0,1,1),1280,720,null,out var quad));
        Assert.Equal((1,2,10,5),(quad.X,quad.Y,quad.Width,quad.Height));
        Assert.Equal(new System.Numerics.Vector4(1.75f,2.25f,8.5f,4.5f),quad.Data.Fill);
        Assert.Equal(Mask,quad.Texture);
        Assert.False(SceneQuad.Project(sprite,new(0,0,.00001,.00001),1280,720,null,out _));
        foreach (var draw in new[] { sprite with { Paint = new Image(Mask,15) },
            sprite with { Clip = new Rect(0,0,12,10) }, sprite with { Bounds = Stage } })
        {
            Assert.True(SceneQuad.Project(draw,new(0,0,1,1),1280,720,null,out var other));
            Assert.Equal(1f,other.Data.Style.Z);
        }
    }

    [Theory]
    [InlineData("background", 1)]
    [InlineData("sprite", 0)]
    public void OnlyTheEnlargedBackdropDropsTheRepeatedClip(string layer, int overscan)
    {
        var draw = new Draw(new(-24,-18,1344,756),new(0,0,1280,720),new Image(new("scene",1)),Layer: layer);
        Assert.True(SceneQuad.Project(draw,new(.25,0,.95,.95),1280,720,null,out var quad));
        Assert.Equal(8f, quad.Data.Style.Z);
        Assert.Equal((float)overscan, quad.Data.Style.X);
        Assert.True(SceneQuad.Project(draw with { Bounds = draw.Clip },new(.25,0,.95,.95),1280,720,null,out quad));
        Assert.Equal(0f, quad.Data.Style.X);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void RejectInvalidCaptionAndContourMetrics(double advance)
    {
        Text text = new("A","Arial","en",15,400,0xFFFFFFFF,[],Alignment.Center);
        FramePlan.Compose([Fill with { Paint = text with { CaptionAdvance = 9 } }],Catalog);
        Assert.Throws<InvalidDataException>(() =>
            FramePlan.Compose([Fill with { Paint = text with { DisplayScale = advance } }],Catalog));
        Assert.Throws<InvalidDataException>(() =>
            FramePlan.Compose([Fill with { Paint = new Rectangle(0) { FillRadius = advance } }],Catalog));
        Assert.Throws<InvalidDataException>(() =>
            FramePlan.Compose([Fill with { Paint = text with { CaptionAdvance = advance } }],Catalog));
    }

    [Fact]
    public void TwoProgramsAndOverlayConsumeThePreviousCompleteTarget()
    {
        var next = ((ApplyProgram)Effect.Paint) with { Parameters = [new("strength",[.75])] };
        var plan = FramePlan.Compose([Fill,Effect,Effect with {Paint = next},Fill], Catalog);
        Assert.Equal(4,plan.Passes.Length);
        Assert.Null(plan.Passes[0].Source);
        for (int i=1;i<4;i++) Assert.Equal(plan.Passes[i-1].Output,plan.Passes[i].Source);
        Assert.Equal(3,plan.Result.Id);
        Assert.Equal(Mask,Assert.Single(plan.Textures).Key);
        Assert.Equal(.75,Assert.Single(next.Parameters[0].Values));
        Assert.Same(plan,plan.WithCommands(plan.Commands));
    }

    [Fact]
    public void InvalidTargetDependenciesCannotReachAReceiver()
    {
        FramePass draw = new(First,null,0,1);
        FramePass filter = new(Last,First,1,1);
        void Reject(FramePass a, FramePass b) => Assert.Throws<InvalidDataException>(() =>
            FramePlan.Create([Fill,Effect],[a,b],Catalog));
        Reject(draw,filter with {Source = null});
        Reject(draw,filter with {Source = Last});
        Reject(draw with {Source = Last},filter);
        Reject(draw,filter with {Output = First});
        Reject(draw,filter with {First = 0});
        Reject(draw,filter with {Output = new(1,new(PixelEncoding.Linear16F,AlphaMode.Premultiplied))});
        Reject(draw,filter with {Output = new(1,new(PixelEncoding.Srgb8,AlphaMode.Straight))});
        Assert.Throws<InvalidDataException>(() => FramePlan.Compose([Effect],Catalog));
        Assert.Throws<InvalidDataException>(() => FramePlan.Create([Fill,Effect],[draw],Catalog));
        Assert.Throws<InvalidDataException>(() => FramePlan.Create([Fill,Effect],[new(First,null,0,2)],Catalog));
    }

    [Fact]
    public void RejectForeignStaleOrUnboundInputsAndBadValues()
    {
        var fx = (ApplyProgram)Effect.Paint;
        void Reject(ApplyProgram invalid) => Assert.Throws<InvalidDataException>(() =>
            FramePlan.Compose([Fill,Effect with {Paint = invalid}],Catalog));
        Reject(fx with {Program = Mask});
        Reject(fx with {Program = Shader with {Revision = 4}});
        Reject(fx with {Textures = [new("image",Mask)]});
        Reject(fx with {Textures = [new("input",Mask with {Variant = "quarter"})]});
        Reject(fx with {Parameters = [new("strength",[double.NaN])]});
        Reject(fx with {Parameters = [new("mask",[.75])]});
        foreach (var key in new[] { Mask with {Project="another"}, Mask with {Revision=2}, Shader })
            Assert.Throws<InvalidDataException>(() => FramePlan.Compose([new(Stage,Stage,new Image(key))],Catalog));
        Assert.Throws<InvalidDataException>(() => FramePlan.Compose([Fill with { Opacity = 1.1 }],Catalog));
        Assert.Throws<InvalidDataException>(() => FramePlan.Compose([Fill with { Clip = Stage with { X = double.NaN } }],Catalog));
        Assert.Throws<InvalidDataException>(() => FramePlan.Compose([Fill with { Paint =
            new Text("😀","Segoe UI","ru",12,400,0,[]){Length=1} }],Catalog));
    }

    [Theory]
    [InlineData(1280,720,1.5,1.5,1920,1080)]
    [InlineData(961,541,1.25,2,1201,1082)]
    [InlineData(129,301,1.5,1.25,194,376)]
    public async Task FractionalDpiAndClipsUseOneProjection(int w,int h,double dx,double dy,int pixelWidth,int pixelHeight)
    {
        var stream = await Session(SceneSnapshot.Empty);
        using var surface = new SceneSurface(stream,new Recorder());
        var frame = surface.Prepare(new(w,h,dx,dy),TimeSpan.Zero,new(),SceneResources.Empty)!;
        Assert.Equal((pixelWidth,pixelHeight),(frame.Width,frame.Height));
        var pixel = frame.Projection.Pixels(new(347.25,183.5,20,20));
        var logical = frame.Projection.Logical(pixel.X,pixel.Y);
        Assert.Equal(347.25,logical.X,9);
        Assert.Equal(183.5,logical.Y,9);
        var resized = surface.Prepare(View,TimeSpan.Zero,new(),SceneResources.Empty)!;
        Assert.Same(frame.Plan,resized.Plan);
        Assert.NotEqual(frame.Projection,resized.Projection);
        Assert.False(surface.TryPresent(frame));
        Assert.Equal(new PixelRect(0,0,10,5),resized.Projection.Scissor(new(-2,-2,12.5,7),20,20));
        Assert.Equal(new PixelRect(10,0,10,5),resized.Projection.Scissor(new(10.5,0,12,5),20,20));
    }

    private static async Task<SceneSession> Session(SceneSnapshot scene)
    {
        var session = new SceneSession();
        var snapshot = new RuntimeSnapshot(new("C",1280,720,"#123456"),new("idle","","",[]),scene);
        await session.ConfirmAsync(session.BeginSession(),1,new("ru",1280,720),_=>Task.FromResult(snapshot));
        return session;
    }

    [Fact]
    public async Task RevisionsCannotRewindOrCrossProjectsAndSurfaces()
    {
        var session = await Session(SceneSnapshot.Empty);
        var recorder = new Recorder();
        using var a = new SceneSurface(session,recorder);
        using var b = new SceneSurface(session,recorder);
        var old = a.Prepare(View,TimeSpan.Zero,new(),SceneResources.Empty)!;
        var current = SceneResources.Empty with {Revision=2};
        var fresh = b.Prepare(View,TimeSpan.Zero,new(),current)!;
        Assert.Null(a.Content);
        Assert.False(a.TryPresent(old));
        Assert.Null(a.Prepare(View,TimeSpan.Zero,new(),SceneResources.Empty));
        Assert.Null(a.Prepare(View,TimeSpan.Zero,new(),current with {Project="another"}));
        Assert.True(b.TryPresent(fresh));
        Assert.Same(fresh,Assert.Single(recorder.Frames));
    }

    [Fact]
    public async Task MotionIsSampledFromAnOriginAndNeverAccumulated()
    {
        var scene = SceneSnapshot.Empty with { Character="game/actor.png",Position="right", CharacterMotion=new(-96,-32,.1),
            Camera=new(1.05,8,0,.1) };
        var stream = await Session(scene);
        using var surface = new SceneSurface(stream,new Recorder());
        var assets = RecordTests.Resources(false);
        Rect At(int ms) => surface.Prepare(View,TimeSpan.Zero,new(CharacterWidth:320),assets,
            motion:new(new(),new(),new(),TimeSpan.FromMilliseconds(ms)))!.Commands.Single(x=>x.Layer=="sprite").Bounds;
        Assert.Equal(new Rect(960,400,320,320),At(0));
        Rect half = At(50);
        Assert.Equal(922.8,half.X,6);
        Assert.Equal(883.2,At(100).X,6);
        Assert.Equal(half,At(50));
        Assert.Equal(At(100),At(110));
    }
}
