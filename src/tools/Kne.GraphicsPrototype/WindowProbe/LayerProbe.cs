// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using KNE;
using KNE.Graphics.Abstractions;
using KNE.Rendering;
using Kne.GraphicsPrototype.Adapter;
using SkiaSharp;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe partial class SceneProbe
{
    internal static int Layers(string[] args)
    {
        if (args is not ["layers", "vk" or "gl", var root, var reference, "sync" or "free"])
            throw new ArgumentException("layers vk|gl root reference sync|free");
        bool vk = args[1] == "vk", sync = args[4] == "sync";
        var folder = Directory.CreateDirectory(Path.Combine(root,args[1]+"-"+args[4])).FullName;
        using var video = new SdlVideo();
        using var window = new SdlWindow("KNE 6.4",vk,1280,720);
        var (assets,resources,theme) = LoadScene();
        string night = Path.Combine(reference,"night.png");
        using var loader = new ImageLoader(new());
        using var lease = loader.LoadAsync(new(new(new("night",1),4,3,default),night,new FileInfo(night).Length),
            default).GetAwaiter().GetResult();
        assets.Add(new("night",1),lease.Value);
        // Quadrants expose a mirrored UV, wrong rotation pivot or scissor.
        assets.Add(new("marker",1),new(2,2,[255,0,0,255, 0,255,0,255, 0,0,255,255, 255,255,255,255]));
        Rect stage = new(0,0,1280,720);
        resources = resources with
        {
            Images = resources.Images.Add("game/night.png",new("night",4,3)).Add("marker",new("marker",2,2)),
            Screens = resources.Screens.Add("panel", [
                new(new(80,100,300,160),stage,new Rectangle(0xFFFF0000)),
                new(new(100,120,240,100),stage,new Rectangle(0xFF00FF00))
            ])
        };
        using var font = new SceneTypography(folder);
        using var layer = new SkiaLayer(font,(_,_)=>{});
        var request = new SurfaceRequest(1280,720,Validation:vk,Readback:true,VSync:sync);
        using ISceneOutput gpu = vk ? new VulkanOutput(window,request,layer:layer) : new GlOutput(window,request,layer:layer);
        gpu.Initialize(assets,ControlShaders.For(vk ? root : null,true));
        var uploads = gpu.Resources.Stats.Uploads;
        var session = new SceneSession();
        var view = new GameViewport(1280,720,1,1);
        byte[] pixels = [];
        gpu.Capture = data => pixels = data;
        void Publish(RuntimeSnapshot snapshot)
        {
            session.ConfirmAsync(session.BeginSession(),1,new("ru",1280,720),_=>Task.FromResult(snapshot))
                .GetAwaiter().GetResult();
        }
        void Pixel(int x,int y,int r,int g,int b)
        {
            int i = (y*1280+x)*4;
            if (Math.Abs(pixels[i]-b)>1 || Math.Abs(pixels[i+1]-g)>1 || Math.Abs(pixels[i+2]-r)>1 || pixels[i+3]!=255)
                throw new InvalidDataException($"({x},{y}) RGB {pixels[i+2]},{pixels[i+1]},{pixels[i]} expected {r},{g},{b}");
        }
        int count = 0, worst = 0;
        var samples = new List<string> { "api,sync,frame,pixels,different,max,firstX,firstY" };
        void Compare(string name)
        {
            CheckProbe(pixels.Length == 1280*720*4,"readback");
            WritePng(folder,name,pixels,1280,720);
            // Compare all pixels against the first backend, including alpha.
            if (!vk || !sync)
            {
                using var baseline = SKBitmap.Decode(Path.Combine(root,"vk-sync",name+".png"));
                using var bgra = baseline.Copy(SKColorType.Bgra8888);
                var other = bgra.GetPixelSpan();
                int different = 0, max = 0, x = -1, y = -1;
                byte[] diff = new byte[pixels.Length];
                for (int i=0;i<pixels.Length;i+=4)
                {
                    int error = 0;
                    for (int j=0;j<4;j++) error = Math.Max(error,Math.Abs(pixels[i+j]-other[i+j]));
                    diff[i+3] = 255;
                    if (error == 0) continue;
                    different++;
                    diff[i+2] = (byte)Math.Min(255,error*32);
                    if (error <= max) continue;
                    max = error;
                    x = i/4%1280;
                    y = i/4/1280;
                }
                samples.Add($"{args[1]},{gpu.Info.Sync},{name},{pixels.Length/4},{different},{max},{x},{y}");
                WritePng(folder,name+"-diff",diff,1280,720);
                worst = Math.Max(worst,max);
                CheckProbe(max<=1,$"{name} max={max} at {x},{y}");
            }
            count++;
            Pump();
        }

        // Real project snapshot. Map logical samples into the independent
        // WPF capture, which includes the original window's letterboxing.
        var records = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(reference,"session.json")));
        Publish(RecordedScene.Snapshot(records,2));
        using (var surface = new SceneSurface(session,gpu,font.Engine))
        {
            CheckProbe(surface.TryPresent(surface.Prepare(view,default,theme,resources)!),"snapshot");
            Compare("motion");
            using var wpf = SKBitmap.Decode(Path.Combine(reference,"motion.png"));
            double scale = Math.Min(wpf.Width/1280d,wpf.Height/720d);
            foreach (var (x,y) in new[] { (20,20),(1250,20),(1050,410),(20,700),(1250,700) })
            {
                var c = wpf.GetPixel((int)(wpf.Width/2d+(x-640)*scale),(int)(wpf.Height/2d+(y-360)*scale));
                Pixel(x,y,c.Red,c.Green,c.Blue);
            }
        }

        using var player = new ScenePlayback(session,gpu,60,typography:font.Engine);
        int ms = 0;
        void Start(SceneSnapshot scene) => Publish(new(new("C",1280,720,"#000000"),new("idle","","",[]),scene));
        void Tick(string name,int delta=0)
        {
            pixels = [];
            CheckProbe(player.Render(TimeSpan.FromMilliseconds(ms+=delta),view,theme,resources),name);
            Compare(name);
        }
        var actor = SceneSnapshot.Empty with
        {
            Character = "marker", Position = "right", CharacterMotion = new(80,0,1,1),
            CharacterAnimation = new("rotate",1,90,1)
        };
        Start(actor);
        Tick("start");
        Pixel(980,420,255,0,0);
        Pixel(1260,420,0,255,0);
        Pixel(980,700,0,0,255);
        Pixel(1260,700,255,255,255);
        Tick("half",500);
        Tick("end",500);
        Pixel(1039,420,0,0,0);
        Pixel(1040,420,0,0,255);
        Pixel(1279,420,255,0,0);
        CheckProbe(player.Deadline==null,"idle deadline");
        for (int i=0;i<120;i++)
            CheckProbe(!player.Render(TimeSpan.FromMilliseconds(ms+=17),view,theme,resources),"idle tick");

        var screen = SceneSnapshot.Empty with
        {
            OverlayScreen="panel", ScreenOpacity=.5, Camera=new(1,400,0),
            Title="Title", Watermark=new("KNE","bottom-right",.7), GlobalTimer=new(true,"mm:ss:fff",0)
        };
        Start(screen with { ScreenLayer="main" });
        Tick("main");
        Pixel(150,160,0,0,0);
        Pixel(550,160,0,128,0);
        // A shared omission would pass the cross-API comparison, so
        // independently check the title, watermark and timer for glyph ink.
        void Ink(int x,int y,int width,int height)
        {
            for (int row=y;row<y+height;row++)
                for (int col=x;col<x+width;col++)
                    if (pixels[4*(1280*row+col)]>100) return;
            throw new InvalidDataException($"Missing ink in {x},{y},{width},{height}");
        }
        Ink(500,310,280,100);
        Ink(1200,680,80,40);
        Ink(540,16,200,30);
        Start(screen);
        Tick("overlay");
        Pixel(150,160,0,128,0);
        Pixel(550,160,0,0,0);
        Start(actor with { CharacterAnimation=new("fade_in",1,1,1),Flash=new("#FFFFFF",1,1) });
        Tick("flash");
        Pixel(1000,430,255,255,255);
        Tick("fade",500);
        Pixel(1020,430,192,128,128);

        foreach (var kind in Enum.GetValues<PatternKind>())
        {
            theme = theme with { Backdrop=new(kind,0xFFFFFFFF,18,1) };
            Start(SceneSnapshot.Empty);
            Tick(kind+"0");
            var first = pixels;
            Tick(kind+"1",1000);
            CheckProbe(!first.SequenceEqual(pixels),"pattern did not move");
        }
        Start(SceneSnapshot.Empty with { BackgroundsCleared=true });
        Tick("clear");
        Pixel(240,60,0,0,0);
        gpu.Drain();
        if (samples.Count > 1) File.WriteAllLines(Path.Combine(folder,"pixels.csv"),samples);
        CheckProbe(uploads==gpu.Resources.Stats.Uploads,"motion re-uploaded a texture");
        Console.WriteLine($"layers {args[1]} {gpu.Info.Sync} frames={count} max={worst} WPF=5 uploads={uploads} extra=0 idle=0/120");
        return 0;
    }
}
