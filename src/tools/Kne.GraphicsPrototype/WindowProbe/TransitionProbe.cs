// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using System.Text.Json;
using KNE;
using KNE.Graphics.Abstractions;
using KNE.Rendering;
using Kne.GraphicsPrototype.Adapter;
using SkiaSharp;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe partial class SceneProbe
{
    internal static int Transitions(string[] args)
    {
        if (args is not ["transitions","vk" or "gl",var root,var reference])
            throw new ArgumentException("transitions vk|gl root reference");
        bool vk = args[1] == "vk";
        string folder = Directory.CreateDirectory(Path.Combine(root,args[1])).FullName;
        using var video = new SdlVideo();
        using var font = new SceneTypography(folder);
        using var layer = new SkiaLayer(font,(_,_)=>{});
        var pair = ControlShaders.For(vk ? root : null,false);
        var stage = new Rect(0,0,1280,720);
        var source = new Asset("before",1);
        var destination = new Asset("after",1);
        var manifest = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(reference,"transitions.json")));
        using var sheet = SKBitmap.Decode(Path.Combine(reference,"transitions.png"));

        // Use the original full-resolution inputs. The WPF contact
        // sheet is only an independent oracle for the composited pixels.
        Pixels Original(string name)
        {
            using var png = SKBitmap.Decode(Path.Combine(reference,name+".png"));
            using var full = png.Copy(SKColorType.Rgba8888);
            return new((uint)full.Width,(uint)full.Height,full.GetPixelSpan().ToArray());
        }
        var textures = new Dictionary<Asset,Pixels> { [source]=Original("strong"),[destination]=Original("after") };
        var table = new ResourceTable("prototype",1,textures.ToImmutableDictionary(k=>k.Key,
            k=>new TextureRequest(k.Key,(int)k.Value.Width,(int)k.Value.Height,default)),[]);
        DrawingFrame Still(Asset texture) => new(new(1,1,1,1),new(0,0,.125,.125),default,
            FramePlan.Compose([new(stage,stage,new Image(texture))],table)) { Width=160,Height=90 };

        int row = 0, worst = 0, different = 0, keyErrors = 0;
        var report = new List<string> { "name,phase,above1,max" };
        using (var window = new SdlWindow("KNE 6.7",vk,160,90))
        {
            var request = new SurfaceRequest(160,90,Validation:vk,Readback:true,VSync:false);
            using ISceneOutput gpu = vk ? new VulkanOutput(window,request,layer:layer) : new GlOutput(window,request,layer:layer);
            gpu.Initialize(textures,pair);
            using var archive = new FileStream(Path.Combine(root,"vk.bgra"),vk?FileMode.Create:FileMode.Open,
                vk?FileAccess.Write:FileAccess.Read);
            byte[] data = [], baseline = new byte[160*90*4];
            gpu.Capture = pixels => data = pixels;
            foreach (var sample in manifest.GetProperty("samples").EnumerateArray())
            {
                string name = sample.GetProperty("name").GetString()!;
                var a = Still(source);
                var b = Still(destination);
                for (int step=0;step<=4;step++)
                {
                    gpu.Present(b with { Transition=SceneTransitions.Between(a,b,name,step/4d) });
                    Pump();
                    CheckProbe(data.Length==baseline.Length,"transition capture");
                    if (vk) archive.Write(data);
                    else
                    {
                        archive.ReadExactly(baseline);
                        for (int i=0;i<data.Length;i++) worst=Math.Max(worst,Math.Abs(data[i]-baseline[i]));
                        CheckProbe(worst<=1,$"{name} {step} max={worst}");
                    }
                    int bad = 0, max = 0;
                    for (int y=0;y<90;y++)
                    for (int x=0;x<160;x++)
                    {
                        int i = 4*(y*160+x);
                        var expected = sheet.GetPixel(step*160+x,row*90+y);
                        int error = Math.Max(Math.Max(Math.Abs(data[i]-expected.Blue),Math.Abs(data[i+1]-expected.Green)),
                            Math.Max(Math.Abs(data[i+2]-expected.Red),Math.Abs(data[i+3]-expected.Alpha)));
                        if (error>1) bad++;
                        max = Math.Max(max,error);
                    }
                    if (step is 0 or 2 or 4) keyErrors += bad;
                    report.Add($"{name},{step},{bad},{max}");
                    different += bad;
                }
                if (name == "dissolve")
                {
                    var partial = b with { Transition=SceneTransitions.Between(a,b,name,.5) };
                    var interrupted = b with { Transition=SceneTransitions.Between(partial,b,"pushup",0) };
                    var inputs = interrupted.ReplayTextures();
                    CheckProbe(inputs.Length==2 && b.ReplayTextures().Length==1,"recovery textures");
                    gpu.Present(partial);
                    var half = data;
                    gpu.Present(b);
                    gpu.Replace(inputs,textures,default);
                    gpu.Present(interrupted);
                    CheckProbe(data.SequenceEqual(half),"reconstructed bitmap composite");
                }
                gpu.Present(b);
                CheckProbe(gpu.Resources.Pictures.Frames.Count==0,"stale endpoints");
                row++;
            }
        }
        File.WriteAllLines(Path.Combine(folder,"wpf.csv"),report);
        CheckProbe(row==46 && keyErrors==0,$"WPF start/middle/end pixels {keyErrors}");
        TransitionLifetime(vk,folder,layer,pair,textures,reference,font);
        Console.WriteLine($"transitions {args[1]} samples={row*5} apiMax={(vk ? "reference" : worst)} wpfAbove1={different} keyAbove1={keyErrors}");
        return 0;
    }

    private static void TransitionLifetime(bool vk, string folder, SkiaLayer layer, ShaderPair pair,
        Dictionary<Asset,Pixels> textures,string reference,SceneTypography font)
    {
        using var window = new SdlWindow("KNE 6.7",vk,1280,720);
        ISceneOutput Open()
        {
            var request = new SurfaceRequest(1280,720,Validation:vk,Readback:true,VSync:false);
            ISceneOutput output = vk ? new VulkanOutput(window,request,layer:layer) : new GlOutput(window,request,layer:layer);
            try { output.Initialize(textures,pair); return output; }
            catch { output.Dispose(); throw; }
        }
        ISceneOutput gpu = Open();
        byte[] Capture(DrawingFrame f)
        {
            byte[] result = [];
            gpu.Capture = data => result=data;
            try { gpu.Present(f); }
            finally { gpu.Capture = null; }
            Pump();
            CheckProbe(result.Length==4*f.Width*f.Height,"capture size");
            return result;
        }
        var samples = new List<object>();
        void Memory(string point)
        {
            gpu.Drain();
            SampleHost(folder,point);
            samples.Add(new { point,gpu.Resources.Stats });
        }
        Rect bounds = new(0,0,1280,720);
        DrawingFrame Solid(uint color) => new(new(1,1,1,1),new(0,0,1,1),default,
            FramePlan.Compose([new(bounds,bounds,new Rectangle(color))],ResourceTable.Empty)) { Width=1280,Height=720 };
        var red = Solid(0xFFFF0000);
        var blue = Solid(0xFF0000FF);
        var green = Solid(0xFF00FF00);
        var half = blue with { Transition = SceneTransitions.Between(red,blue,"dissolve",.5) };
        var replace = green with { Transition = SceneTransitions.Between(half,green,"wipeleft",0) };
        try
        {
            gpu.Present(blue);
            Memory("before");
            int owners = gpu.Resources.Stats.Owners;
            var middle = Capture(half);
            CheckProbe(middle[0] is 127 or 128 && middle[2] is 127 or 128,"half dissolve");
            int builds = gpu.Resources.Pictures.Builds;
            for (int i=0;i<30;i++) gpu.Present(half);
            CheckProbe(gpu.Resources.Pictures.Builds==builds,"repaint rebaked input");
            Memory("pair");
            CheckProbe(middle.SequenceEqual(Capture(replace)),"replacement changed pixels");
            Memory("replacement");
            var wipe = green with { Transition=SceneTransitions.Between(half,green,"wipeleft",.5) };
            var expected = Capture(wipe);
            CheckProbe(expected[0]==middle[0] && expected[4*1279+1]==255,"wipe direction");
            long peak = gpu.Resources.Stats.TargetCreates;
            for (int i=0;i<30;i++)
            {
                gpu.Present(green);
                gpu.Present(half);
                gpu.Present(wipe);
                Pump();
            }
            CheckProbe(gpu.Resources.Stats.TargetCreates==peak,"growing target pool");
            Memory("repeat");
            gpu.Present(green);
            CheckProbe(gpu.Resources.Stats.Owners==owners,"targets pinned");
            Memory("completed");
            gpu.Resources.Trim(0);
            Memory("trim");
            CheckProbe(expected.SequenceEqual(Capture(wipe)),"replay after trim");
            window.Resize(960,540);
            gpu.Rebuild(960,540,OutputLoss.Outdated);
            var resized = Capture(wipe with { Width=960, Height=540, Projection=new(0,0,.75,.75) });
            CheckProbe(resized[0]==middle[0] && resized[4*959+1]==255,"resize");
            window.Resize(1280,720);
            gpu.Rebuild(1280,720,OutputLoss.Outdated);
            CheckProbe(expected.SequenceEqual(Capture(wipe)),"restore");
            gpu.Dispose();
            gpu = Open();
            CheckProbe(expected.SequenceEqual(Capture(wipe)),"device replacement");
            gpu.Present(green);
            CheckProbe(gpu.Resources.Stats.Owners==owners,"targets pinned");
            Memory("restored");
            CustomTransition(gpu,layer,vk);
            RecordedTransition(gpu,layer,vk,reference,font);
        }
        finally { gpu.Dispose(); }
        CheckProbe(gpu.Resources.Stats.Owners==0,"device leak");
        SampleHost(folder,"closed");
        File.WriteAllBytes(Path.Combine(folder,"targets.json"),JsonSerializer.SerializeToUtf8Bytes(samples));
    }

    private static void RecordedTransition(ISceneOutput gpu,SkiaLayer layer,bool vk,string reference,SceneTypography font)
    {
        var (assets,resources,theme) = LoadScene();
        string night = Path.Combine(reference,"night.png");
        using var loader = new ImageLoader(new());
        using var lease = loader.LoadAsync(new(new(new("night",1),4,3,default),night,new FileInfo(night).Length),
            default).GetAwaiter().GetResult();
        assets.Add(new("night",1),lease.Value);
        resources = resources with { Images = resources.Images.Add("game/night.png",new("night",4,3)) };
        gpu.Replace(DeviceResources.Describe(assets),assets,default);
        var records = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(reference,"session.json")));
        var files = new[] { "strong", "lines" }.ToImmutableDictionary(name=>"game/"+name+".kneshader",
            name=>File.ReadAllText(Path.Combine(reference,name+".kneshader")));
        var session = new SceneSession();
        var cache = new ProjectShaderCache();
        long generation = session.BeginSession();
        using var player = new ScenePlayback(session,gpu,60,typography:font.Engine);
        var current = resources;
        void Publish(int version)
        {
            var shot = RecordedScene.Snapshot(records,version);
            var batch = cache.Prepare(resources,shot.Visuals,files);
            layer.Effects.Publish(batch.Kernels,vk,default,()=>true);
            current = batch.Resources;
            session.ConfirmAsync(generation,version,new("ru",1280,720),_=>Task.FromResult(shot)).GetAwaiter().GetResult();
        }
        byte[] Capture(int ms)
        {
            byte[] data = [];
            gpu.Capture = pixels => data=pixels;
            try { CheckProbe(player.Render(TimeSpan.FromMilliseconds(ms),new(1280,720,1,1),theme,current),"visit"); }
            finally { gpu.Capture = null; }
            CheckProbe(data.Length==1280*720*4,"visit size");
            return data;
        }

        // The next visit no longer publishes strong.kneshader. The left
        // half must still use the previous visit's frozen shader and time.
        Publish(8);
        var before = Capture(0);
        Publish(9);
        var start = Capture(20);
        var middle = Capture(95);
        CheckProbe(player.InTransition,"missing wipe");
        // Simulate loss of all cached endpoint pictures at the same clock
        // tick. The active program collection now belongs to visit 9.
        gpu.Resources.ClearPictures();
        byte[] replay = [];
        gpu.Capture = pixels => replay=pixels;
        try { CheckProbe(player.Render(TimeSpan.FromMilliseconds(95),new(1280,720,1,1),theme,current,restored:true),"resubmit"); }
        finally { gpu.Capture = null; }
        CheckProbe(replay.SequenceEqual(middle),"restored visit");
        var end = Capture(170);
        CheckProbe(!player.InTransition && gpu.Resources.Pictures.Frames.Count==0,"wipe release");
        CheckProbe(!start.SequenceEqual(end) && !middle.SequenceEqual(end) && !middle.SequenceEqual(start),"wipe content");
        for (int i=0;i<start.Length;i++)
        {
            CheckProbe(Math.Abs(before[i]-start[i])<=1,"shader replay");
            if (i/4%1280<640) CheckProbe(middle[i]==start[i],"frozen half");
        }
    }

    private static void CustomTransition(ISceneOutput gpu,SkiaLayer layer,bool vk)
    {
        const string key = "game/clock.kneshader";
        var files = ImmutableDictionary<string,string>.Empty.Add(key,"""
            {"Version":1,"IsShader":true,"Nodes":[
              {"Id":"time","Kind":"ShaderTime","Shader":{}},
              {"Id":"out","Kind":"ShaderOutput","Shader":{"Inputs":{"Color":{"Node":"time"}}}}
            ]}
            """);
        var cache = new ProjectShaderCache();
        var session = new SceneSession();
        long generation = session.BeginSession();
        using var player = new ScenePlayback(session,gpu,60);
        var assets = SceneResources.Empty;
        void Start(int id, bool custom)
        {
            var scene = SceneSnapshot.Empty with
            {
                Scene = new("test","main",id,new() { InitialState=default,
                    EntryTransition = custom ? new("custom",2,key) : new() })
            };
            var batch = cache.Prepare(SceneResources.Empty,scene,files);
            assets = batch.Resources;
            layer.Effects.Publish(batch.Kernels,vk,default,()=>true);
            var shot = new RuntimeSnapshot(new("C",1280,720,"#FF0000"),new("idle","","",[]),scene);
            session.ConfirmAsync(generation,id,new("ru",1280,720),_=>Task.FromResult(shot)).GetAwaiter().GetResult();
        }
        byte[] pixels = [];
        void Show(int ms)
        {
            gpu.Capture = data => pixels=data;
            try { CheckProbe(player.Render(TimeSpan.FromMilliseconds(ms),new(1280,720,1,1),new(),assets),"custom"); }
            finally { gpu.Capture = null; }
        }
        Start(1,false);
        Show(0);
        Start(2,true);
        Show(10);
        Show(1010);
        // Time returns .5 in all four channels. Premultiplication and
        // entry opacity turn this into .125 before display.
        CheckProbe(pixels.Take(3).All(c=>c is 31 or 32),"normalized transition time");
        CheckProbe(player.SkipTransition() && !player.SkipTransition(),"skip exactly once");
        Show(1011);
        CheckProbe(pixels[2]==255 && gpu.Resources.Pictures.Frames.Count==0,"skip cleanup");
        Start(3,true);
        Show(1050);
        CheckProbe(gpu.Resources.Pictures.Frames.Count>0,"missing custom target");
        player.Dispose();
        CheckProbe(gpu.Resources.Pictures.Frames.Count==0,"closed playback pinned targets");
    }
}
