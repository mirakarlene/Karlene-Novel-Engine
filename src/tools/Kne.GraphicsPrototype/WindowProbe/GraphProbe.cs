// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using KNE;
using KNE.Graphics.Abstractions;
using KNE.Rendering;
using Kne.GraphicsPrototype.Adapter;
using SkiaSharp;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe partial class SceneProbe
{
    internal static int Graphs(string[] args)
    {
        bool measure = args is [..,"measure"];
        if (measure) args = args[..^1];
        if (args is not ["graphs","vk" or "gl",var root,var reference]) throw new ArgumentException("graphs vk|gl root reference");
        bool vk = args[1] == "vk";
        var sinceEntry = Stopwatch.StartNew();
        var folder = Directory.CreateDirectory(Path.Combine(root,args[1])).FullName;
        using var video = new SdlVideo();
        using var window = new SdlWindow("KNE 6.6",vk,1280,720);
        var (assets,resources,theme) = LoadScene();
        string night = Path.Combine(reference,"night.png");
        using var loader = new ImageLoader(new());
        using var lease = loader.LoadAsync(new(new(new("night",1),4,3,default),night,new FileInfo(night).Length),
            default).GetAwaiter().GetResult();
        assets.Add(new("night",1),lease.Value);
        resources = resources with { Images = resources.Images.Add("game/night.png",new("night",4,3)) };
        assets.Add(new("solid",1),new(1,1,[255,0,0,255]));
        resources = resources with { Images = resources.Images.Add("solid",new("solid",1,1)) };
        using var font = new SceneTypography(folder);
        using var layer = new SkiaLayer(font,(_,_)=>{},window.ScreenOrigin);
        var request = new SurfaceRequest(1280,720,Validation:vk && Environment.GetEnvironmentVariable("VK_LAYER_PATH") != null,Readback:!measure,VSync:false);
        using ISceneOutput gpu = vk ? new VulkanOutput(window,request,layer:layer) : new GlOutput(window,request,layer:layer);
        gpu.Initialize(assets,ControlShaders.For(vk ? root : null,false));
        var cache = new ProjectShaderCache();
        var library = layer.Effects;
        var session = new SceneSession();
        using var surface = new SceneSurface(session,gpu,font.Engine);
        byte[] pixels = [];
        if (!measure) gpu.Capture = data => pixels = data;
        var files = ImmutableDictionary<string,string>.Empty;
        const string rootKey = "game/root.kneshader", child = "game/child.kneshader";
        string negative = File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"C","negative.kneshader"));
        string lines = File.ReadAllText(Path.Combine(reference,"lines.kneshader"));
        string strong = File.ReadAllText(Path.Combine(reference,"strong.kneshader"));
        var stage = new Rect(0,0,1280,720);
        resources = resources with { Screens = resources.Screens.Add("panel",[
            new(new(40,40,120,120),stage,new Rectangle(0xFFFF0000))]) };
        var names = new Dictionary<string,string> { ["panel"] = "Настройки" };
        var blank = new RuntimeSnapshot(new("C",1280,720,"#204060"),new("idle","","",[]),SceneSnapshot.Empty);
        var project = blank with { Visuals = blank.Visuals with { Shaders = [rootKey] } };
        int worst = 0, compared = 0;
        void Compare(string name)
        {
            WritePng(folder,name,pixels,1280,720);
            if (!vk)
            {
                using var baseline = SKBitmap.Decode(Path.Combine(root,"vk",name+".png"));
                using var bgra = baseline.Copy(SKColorType.Bgra8888);
                var other = bgra.GetPixelSpan();
                int max = 0;
                for (int i=0;i<pixels.Length;i++) max = Math.Max(max,Math.Abs(pixels[i]-other[i]));
                CheckProbe(max<=1,$"{name} max={max}");
                worst = Math.Max(worst,max);
            }
            compared++;
        }
        void Pixel(int x,int y,int r,int g,int b)
        {
            if (measure) return;
            int i = 4*(y*1280+x);
            CheckProbe(Math.Abs(pixels[i]-b)<=1 && Math.Abs(pixels[i+1]-g)<=1 && Math.Abs(pixels[i+2]-r)<=1,
                $"({x},{y}) RGB {pixels[i+2]},{pixels[i+1]},{pixels[i]} expected {r},{g},{b}");
        }
        DrawingFrame Render(RuntimeSnapshot snapshot, string? timing = null, double? value = null, int ms = 0)
        {
            session.ConfirmAsync(session.BeginSession(),1,new("ru",1280,720),_=>Task.FromResult(snapshot)).GetAwaiter().GetResult();
            var state = session.Current!;
            var active = state.Snapshot.Visuals;
            var revision = files;
            var watch = Stopwatch.StartNew();
            var batch = cache.Prepare(resources,active,
                revision,names,value == null ? null : new Dictionary<string,double[]> { [child+"::node"] = [value.Value] });
            double graph = watch.Elapsed.TotalMilliseconds;
            CheckProbe(library.Publish(batch.Kernels,vk,default,
                () => ReferenceEquals(session.Current,state) && ReferenceEquals(files,revision)),"publish");
            double compile = watch.Elapsed.TotalMilliseconds;
            var frame = surface.Prepare(new(1280,720,1,1),TimeSpan.FromMilliseconds(ms),theme,batch.Resources)!;
            pixels = [];
            CheckProbe(surface.TryPresent(frame) && (measure || pixels.Length==1280*720*4),"frame");
            if (timing != null)
                Console.WriteLine(FormattableString.Invariant($"sample {timing} graph={graph:F3} sksl={compile-graph:F3} total={watch.Elapsed.TotalMilliseconds:F3} builds={library.Compilations} sinceEntry={sinceEntry.Elapsed.TotalMilliseconds:F3}"));
            Pump();
            return frame;
        }
        static string Node(ScriptNodeKind kind)
        {
            var graph = ShaderCompiler.Create();
            var node = new GraphNode { Kind = kind, Id = "node", Category = CommandCatalog.Category(kind)!,
                Shader = new CommandDefaults(kind).Shader };
            if (kind == ScriptNodeKind.ShaderContainer) node.Path = child;
            graph.Nodes[1].Shader!.Inputs["Color"] = new(node.Id);
            graph.Nodes.Insert(1,node);
            return graph.Serialize();
        }

        Render(blank);
        Pixel(12,12,32,64,96);
        CheckProbe(library.Compilations==0,"empty");
        files = files.Add(rootKey,Node(ScriptNodeKind.ShaderContainer)).Add(child,Node(ScriptNodeKind.ShaderFloat));
        Render(project,"first",.25);
        Pixel(12,12,16,16,16);
        Render(project,"repeat",.25);
        Render(project,"uniform",.75);
        Pixel(12,12,143,143,143);
        CheckProbe(library.Compilations==1,"uniform reused");
        files = files.SetItem(child,negative);
        Render(project,"include");
        CheckProbe(library.Compilations==2,"include changed");
        Pixel(12,12,223,191,159);
        if (measure) return 0;
        Compare("include");
        var pooled = gpu.Resources.Stats;
        CheckProbe(pooled.TargetHits >= 6,"two targets reused");

        // All links must be ready and still current before replacement.
        var prior = cache.Prepare(resources,project.Visuals,files);
        var next = prior.Kernels[0] with { Key = new Asset("edited",2) };
        int checks = 0;
        CheckProbe(!library.Publish([next],vk,default,()=>++checks==1) && checks==2,"obsolete revision");
        try
        {
            library.Publish([next,next with { Key = new Asset("broken",2), Code = "bad", Origin = "bad.kneshader" }],
                vk,default,()=>true);
            throw new InvalidOperationException("Bad graph accepted");
        }
        catch (InvalidDataException e) when (e.Message.Contains("bad.kneshader")) { }
        int builds = library.Compilations;
        Render(project);
        CheckProbe(library.Compilations==builds,"kept previous publication");
        Pixel(12,12,223,191,159);

        int kinds = 0;
        foreach (var kind in Enum.GetValues<ScriptNodeKind>().Where(ShaderCommands.IsShader))
        {
            if (kind is ScriptNodeKind.ShaderOutput or ScriptNodeKind.ShaderTexture) continue;
            Console.WriteLine("node " + kind);
            files = files.SetItem(rootKey,Node(kind));
            Render(project);
            if (kind == ScriptNodeKind.ShaderLinearGradient)
            {
                Pixel(0,0,0,0,0);
                Pixel(1279,719,255,255,255);
                Render(project with { Visuals = project.Visuals with { BackgroundsCleared = true } });
                Pixel(1279,719,255,255,255);
                Compare("generator");
            }
            kinds++;
        }

        files = files.SetItem(rootKey,negative).Add("game/lines.kneshader",lines).Add("game/strong.kneshader",strong);
        var actor = project with { Visuals = project.Visuals with { Character="solid",Position="right" } };
        files = files.SetItem(rootKey,negative.Replace("scene","sprite"));
        Render(actor);
        Pixel(1200,650,0,255,255);
        Pixel(20,20,32,64,96);
        Compare("sprite");

        files = files.SetItem(rootKey,negative.Replace("scene","background"));
        Render(actor);
        Pixel(1200,650,255,0,0);
        Pixel(20,20,223,191,159);
        Compare("background");
        theme = theme with { Backdrop = new(PatternKind.Dots,0xFFFFFFFF,18,1) };
        Render(actor);
        Compare("dots");
        theme = theme with { Backdrop = null };

        var screen = GraphDocument.Parse(negative);
        screen.Nodes[0].Shader!.Target = "screen";
        screen.Nodes[0].Shader!.Screen = " настройки ";
        files = files.SetItem(rootKey,screen.Serialize()).SetItem(child,negative);
        Render(project);
        Pixel(60,60,32,64,96);
        foreach (string role in new[] { "main","overlay" })
        {
            Render(project with { Visuals = project.Visuals with { OverlayScreen = "panel",ScreenLayer = role,
                ScreenOpacity = 1, Shaders = [rootKey,child] } });
            bool main = role=="main";
            Pixel(60,60,main?255:0,main?0:255,main?0:255);
            Pixel(300,60,223,191,159);
            Compare(role);
        }
        files = files.SetItem(rootKey,negative.Replace("scene","ui"));
        var title = project with { Visuals = project.Visuals with { Title = "ABC" } };
        Render(title with { Visuals = title.Visuals with { Shaders = [] } });
        var ordinary = pixels;
        Render(title);
        CheckProbe(!pixels.SequenceEqual(ordinary),"UI not filtered");
        Pixel(10,10,32,64,96);
        Compare("title");

        // Non-commuting order. At y=0 the even scanline scales by .8.
        files = files.SetItem(rootKey,negative);
        const string scan = "game/lines.kneshader";
        Render(project with { Visuals = project.Visuals with { Shaders = [rootKey,scan] } });
        Pixel(100,0,178,153,127);
        Compare("invert-lines");
        var pair = project with { Visuals = project.Visuals with { Shaders = [scan,rootKey] } };
        Render(pair);
        Pixel(100,0,229,204,178);
        Compare("lines-invert");
        Render(pair,ms:125);
        Pixel(100,0,223,191,159);
        Compare("lines-invert-125");
        Render(project with { Visuals = project.Visuals with { Shaders = [rootKey,scan,child] } });
        Pixel(100,0,77,102,128);
        Compare("three");
        // Hold the publication constant. Only the time changes first, then
        // the scene colour changes as well. A cache indexed by publication
        // alone would continue to display the original blue background.
        var animated = Render(project with { Visuals = project.Visuals with { Shaders = [scan] } });
        Pixel(100,0,26,51,77);
        int hits = gpu.Resources.SourceHits;
        var later = animated with { Time = TimeSpan.FromMilliseconds(125) };
        gpu.Present(later);
        Pixel(100,0,32,64,96);
        CheckProbe(gpu.Resources.SourceHits == hits+1,"missing static input");
        var edited = later.WithCommands(later.Commands.SetItem(0,
            later.Commands[0] with { Paint = new Rectangle(0xFFFF0000) }));
        gpu.Present(edited);
        Pixel(100,0,255,0,0);
        CheckProbe(gpu.Resources.SourceHits == hits+1,"stale static input");
        gpu.Drain();
        gpu.Resources.ReleaseScratch();
        gpu.Present(later);
        Pixel(100,0,32,64,96);
        CheckProbe(gpu.Resources.SourceHits == hits+1,"evicted static input");
        var records = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(reference,"session.json")));
        foreach (int version in new[] { 6,7,8 })
        {
            Render(RecordedScene.Snapshot(records,version));
            Compare("session-"+version);
        }
        var identity = ShaderCompiler.Create().Serialize();
        files = files.SetItem(rootKey,identity);
        builds = library.Compilations;
        Render(project);
        CheckProbe(builds == library.Compilations,"identity bypass");
        Pixel(12,12,32,64,96);
        files = files.SetItem(rootKey,negative);
        Render(project with { Visuals = project.Visuals with { ShaderSuppressions = ["main"] } });
        Pixel(12,12,32,64,96);
        Render(blank);
        Pixel(12,12,32,64,96);
        Console.WriteLine($"graphs {args[1]} nodes={kinds+2} compared={compared} max={worst} hits={gpu.Resources.Stats.TargetHits} peak={gpu.Resources.Stats.PeakTargets}");
        return 0;
    }
}
