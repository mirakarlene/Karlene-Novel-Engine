// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using KNE;
using KNE.Graphics.Abstractions;
using KNE.Rendering;
using KNE.Player.UI;
using Kne.GraphicsPrototype.Adapter;
using KNE.UI.Adapter;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe partial class SceneProbe
{
    internal static int Live(string[] args)
    {
        if (args is not ["ui-session" or "live" or "budget" or "replay-budget","vk" or "gl" or "auto" or "reserve" or "both",var shaders,var folder,var reference])
            throw new ArgumentException("live vk|gl|auto|reserve|both shaders output reference");
        var protocol = Console.Out;
        Console.SetOut(Console.Error);
        if (Directory.Exists(folder)) throw new IOException("Use a new folder");
        Directory.CreateDirectory(folder);
        try
        {
            // Start the optional CPU pass before SDL, file reads and device
            // creation. A legacy replay must not touch the Lidara pipeline.
            long clientStart = Now();
            bool prepare = args[0] is "ui-session" or "live" ||
                Environment.GetEnvironmentVariable("KNE_BUDGET_UI") == "lidara" &&
                Environment.GetEnvironmentVariable("KNE_BUDGET_COLD") != "1";
            var preparation = prepare ? DialogueStartup.Begin() : null;
            using var video = new SdlVideo();
            RunLive(protocol,args[1],shaders,folder,reference,args[0],clientStart,preparation);
            protocol.WriteLine("done");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    internal static int CompareLive(string root)
    {
        const int length = 13*(1280*720+960*540)*4;
        foreach (string mode in new[] { "gl","auto","reserve" })
        {
            using var input = File.OpenRead(Path.Combine(root,"vk","live.bgra"));
            using var other = File.OpenRead(Path.Combine(root,mode,"live.bgra"));
            CheckProbe(input.Length==length && other.Length==length,"incomplete captures");
            byte[] a = new byte[65536], b = new byte[a.Length];
            int max = 0;
            while (input.Position<input.Length)
            {
                int count = input.Read(a);
                other.ReadExactly(b.AsSpan(0,count));
                for (int i=0;i<count;i++) max=Math.Max(max,Math.Abs(a[i]-b[i]));
            }
            CheckProbe(max<=1,$"live {mode} max={max}");
            Console.WriteLine($"vk vs {mode} frames=26 max={max}");
            var names = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(root,"ui-vk","controls.json")))
                .GetProperty("captures");
            // The WPF audit has its own images. Keep the 112 original live
            // captures and the independent source replay separately countable.
            string[] Pages(string api) => File.ReadLines(Path.Combine(root,"ui-"+api,"pages","diff.csv"))
                .Select(line => Path.Combine("pages",line.Split(',')[0]+".png")).ToArray();
            var pages = Pages("vk");
            CheckProbe(pages.Distinct().Count()==32 && pages.Length==32 && pages.SequenceEqual(Pages(mode)),"page captures");
            foreach (string key in names.EnumerateArray().Select(n=>n.GetString()+".png").Concat(pages)
                .Concat(new[]{ "pages/1280-inline-wheel.png", "pages/640-inline-wheel.png" }))
            {
                using var first = SkiaSharp.SKBitmap.Decode(Path.Combine(root,"ui-vk",key));
                using var second = SkiaSharp.SKBitmap.Decode(Path.Combine(root,"ui-"+mode,key));
                CheckProbe(first.Width == second.Width && first.Height == second.Height,"size " + key);
                try { RequirePixels(first.Bytes,second.Bytes); }
                catch (InvalidDataException ex) { throw new InvalidDataException($"vk vs {mode} {key}",ex); }
            }
            Console.WriteLine($"ui vk vs {mode} frames={names.GetArrayLength()} pages={pages.Length} tolerance=1");
        }
        return 0;
    }

    private static void RunLive(TextWriter protocol,string mode,string shaders,string folder,string reference,string routeKind,long clientStart,Task? preparation)
    {
        long started = Now();
        var (assets,resources,theme) = LoadScene();
        string night = Path.Combine(reference,"night.png");
        using var loader = new ImageLoader(new());
        var source = new ImageSource(new(new("night",1),4,3,default),night,new FileInfo(night).Length);
        using var lease = loader.LoadAsync(source,default).GetAwaiter().GetResult();
        assets.Add(source.Request.Key,lease.Value);
        Rect panel = new(294,76,692,568);
        resources = resources with
        {
            Images = resources.Images.Add("game/night.png",new("night",4,3)),
            Screens = resources.Screens.Add("settings",[
                new(panel,panel,new Rectangle(0xFF21162F)),
                new(new(340,114,600,66),panel,new Text("Настройки","Segoe UI","ru",40,400,0xFFFFFFFF,[]))])
        };
        var files = new[] { "lines","strong" }.ToImmutableDictionary(name=>"game/"+name+".kneshader",
            name=>File.ReadAllText(Path.Combine(reference,name+".kneshader")));
        var samples = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(reference,"session.json")));
        using var typography = new SceneTypography(folder);
        if (routeKind=="ui-session")
        {
            preparation!.GetAwaiter().GetResult();
            RunControls(protocol,mode,shaders,folder,assets,resources,theme,typography);
            return;
        }
        if (routeKind!="live")
        {
            Budget(protocol,mode,shaders,folder,assets,resources,theme,files,samples,typography,started,routeKind=="budget",clientStart,preparation);
            return;
        }
        var log = new AllocationLog();
        var faults = new Queue<string>();
        var deliveries = new List<object>();
        var repairs = new List<object>();
        var stream = new SceneSession();
        var local = new SceneSession();
        var single = new SceneSession();
        // WGC attaches to an HWND. A replacement has a new HWND, so
        // account for the observer startup separately from normal replay.
        string? observe = Environment.GetEnvironmentVariable("KNE_LIVE_OBSERVER");
        string? capture = null;
        LiveObserver? observer = null;
        long attach = 0, ready = 0;
        void Observe(RecoveryWindow output)
        {
            if (observe==null || capture==null) return;
            attach = Now();
            observer = new LiveObserver(output,observe,capture);
            ready = Now();
        }
        var route = mode switch { "vk"=>OutputMode.Vulkan, "gl"=>OutputMode.OpenGL, _=>OutputMode.Auto };
        SurfaceHost Open(SceneSession session,OutputMode api,Queue<string> queue,int width)
        {
            var buffer = new CaptureBuffer();
            // Separate pixel check, never part of a timed run. Each recreated
            // Vulkan device must have its own frame ids and timestamp pool.
            bool verifyPasses = Environment.GetEnvironmentVariable("KNE_LIVE_GPU_CHECK") == "1";
            var host = new SurfaceHost(session,api,(candidate,token) => new RecoveryWindow(candidate,
                new(token,queue,candidate,log,buffer,true),typography,shaders,assets,width,width*9/16,controls:false,
                timing:verifyPasses && candidate == OutputMode.Vulkan
                    ? new GpuSamples { ProfilePasses=true, BatchOpening=true, RasterHeight=width*9/16 } : null)
                { Verified = session==stream ? Observe : null });
            try { host.Open([]); return host; }
            catch { host.Dispose(); throw; }
        }
        static RecoveryWindow Window(SurfaceHost host) => (RecoveryWindow)host.Active!;
        if (mode=="both")
        {
            faults.Enqueue("Vulkan/borrow");
            faults.Enqueue("OpenGL/context");
            try
            {
                using var unexpected = Open(stream,route,faults,1280);
                throw new InvalidDataException("Accepted unavailable devices");
            }
            catch (OutputUnavailable failure)
            {
                CheckProbe(log.Balanced && faults.Count==0 && stream.Current==null &&
                    failure.Attempts.Count(a=>a.Stage=="begin")==2,"preflight");
                protocol.WriteLine("unavailable");
                return;
            }
        }
        if (mode=="reserve") faults.Enqueue("Vulkan/borrow");
        // This fixture declares its opening effect. The independent replay
        // deliberately starts cold and compares all pixels, including after
        // device replacement and a fallback to a different graphics API.
        using var firstGraph = new OpeningGraph(resources, "game/lines.kneshader", files);
        using var game = Open(stream,route,faults,1280);
        var first = mode is "gl" or "reserve" ? OutputMode.OpenGL : OutputMode.Vulkan;
        CheckProbe(game.Active!.Api==first && faults.Count==0,"initial selection");
        using var scene = Open(local,first,new(),960);
        using var frame = Open(single,first,new(),960);
        CheckProbe(log.Created["window"]-log.Released.GetValueOrDefault("window")==3,"window count");
        // Keep presentation state per window, independent of GPU replacements.
        // A static draft can paint controls but never acquires an input lease.
        preparation!.GetAwaiter().GetResult();
        using var playerUi = game.CreateDialogue();
        using var previewUi = scene.CreateDialogue();
        using var frameUi = new LidaraDialogue(() => null, focusFirst: false);
        CheckInvalidData(game,resources,files,source,loader);
        var preparedCache = firstGraph.Complete();
        protocol.WriteLine("ready");

        // The second pass consumes only the checked-in recording. Reuse
        // both clients and compare every image without issuing any IPC.
        var commands = new List<string>();
        var once = new List<PresentationEffects>();
        using var archive = new FileStream(Path.Combine(folder,"live.bgra"),FileMode.CreateNew,FileAccess.ReadWrite);
        byte[] frozen = [];
        var stage = new PresentationArea("ru",1280,720);
        var small = new PresentationArea("ru",960,540);
        int reads = 0, pictures = 0;
        for (int pass=0;pass<2;pass++)
        {
            bool live = pass==0;
            var cache = live ? preparedCache : new ProjectShaderCache();
            if (!live) archive.Position = 0;
            var style = theme;
            long playerId = 0, previewId = 0;
            for (int version=1;version<=10;version++)
            {
                Pump();
                if (version is 1 or 8)
                {
                    playerId = game.BeginPlayback(typography.Engine, dialogue: playerUi);
                    previewId = scene.BeginPlayback(typography.Engine, dialogue: previewUi);
                    if (version==8) style = theme with
                    {
                        Footer = [.. theme.Footer.Select(c=>c.Text=="Загрузить" ? c with { Enabled=true } : c)]
                    };
                }
                var expected = RecordedScene.Snapshot(samples,version);
                var a = expected;
                var b = expected;
                string? choice = null;
                if (version == 4)
                {
                    var picked = ClickAnswer(game, playerUi, 2);
                    var other = ClickAnswer(scene, previewUi, 2);
                    CheckProbe(other == picked, "independent preview choice");
                    choice = $"choose {picked.Option}";
                }
                if (live)
                {
                    protocol.WriteLine(version switch
                    {
                        1=>"start", 4=>choice!, 7=>"advance+save", 8=>"load", _=>"advance"
                    });
                    var reply = JsonSerializer.Deserialize<JsonElement>(Console.ReadLine() ?? throw new EndOfStreamException());
                    CheckProbe(reply.GetProperty("version").GetInt32()==version,"publication sequence");
                    a = reply.GetProperty("player").Deserialize<RuntimeSnapshot>()!;
                    b = reply.GetProperty("preview").Deserialize<RuntimeSnapshot>()!;
                    CheckSnapshot(expected,a,false,version);
                    CheckSnapshot(expected,b,true,version);
                    if (version==1)
                    {
                        var frameState = reply.GetProperty("frame").Deserialize<RuntimeSnapshot>()!;
                        CheckProbe(frameState.Story.Identity?.BlockId=="line101" && frameState.Story.Text=="Черновик 101","draft");
                        Accept(single,frame.BeginPlayback(typography.Engine, dialogue: frameUi),1,small,frameState);
                        CheckProbe(frame.Paint(theme,resources),"local frame");
                        frozen = Window(frame).Pixels!.ToArray();
                        WritePng(folder,"frame",frozen,960,540);
                    }
                }
                var x = Accept(stream,playerId,version,stage,a);
                var y = Accept(local,previewId,version,small,b);
                CheckProbe(x.Effects==y.Effects && x.State.ReturnToMenu==(version==10),"effects and menu");
                if (live) once.Add(x.Effects);
                else CheckProbe(once[version-1]==x.Effects,"repeated effects");
                var batch = cache.Prepare(resources,a.Visuals,files);
                var bound = batch.Resources;
                int ms = version < 8 ? (version-1)*250 : (version-8)*250;
                if (version==9)
                {
                    Show(ms,"start");
                    Show(ms+75,"middle");
                    Show(ms+150,"end");
                }
                else
                {
                    Show(ms,"publication");
                    if (version==6) Show(ms+125,"phase125");
                }

                void Show(int time,string point)
                {
                    scene.Elapsed = game.Elapsed = TimeSpan.FromMilliseconds(time);
                    CheckProbe(scene.Paint(style,bound),"preview draw");
                    string? fault = live && mode!="reserve" ? (version,point) switch
                    {
                        (2,_)=>"borrow", (6,"publication")=>"apply", (7,_) when mode=="auto"=>"submitted",
                        (9,"middle")=>"transition", _=>null
                    } : null;
                    var old = Window(game);
                    if (fault!=null) faults.Enqueue(old.Api+"/"+fault);
                    if (fault!=null && observe!=null)
                        capture = Directory.CreateDirectory(Path.Combine(folder,"observe-"+fault)).FullName;
                    long begin = Now(), returned;
                    double? visible = null, overhead = null;
                    try
                    {
                        CheckProbe(game.Paint(style,bound),"player draw");
                        returned = Now();
                        if (capture!=null)
                        {
                            double delay = observer!.Finish(ready,ready,ready,returned);
                            overhead = (ready-attach)/10000d;
                            visible = (ready-begin)/10000d + delay;
                        }
                    }
                    finally
                    {
                        observer?.Dispose();
                        observer = null;
                        capture = null;
                    }
                    var main = Window(game);
                    var other = Window(scene);
                    if (fault!=null)
                    {
                        CheckProbe(main!=old && faults.Count==0 && ReferenceEquals(stream.Current,x.State),"lost publication");
                        repairs.Add(new { version,point,fault,previous=old.Api.ToString(),active=main.Api.ToString(),
                            presentMs=(returned-begin)/10000d,visibleMs=visible,attachMs=overhead });
                    }
                    var drawn = main.Last!;
                    var preview = other.Last!;
                    CheckProbe(drawn.Id.Publication==version && preview.Id.Publication==version &&
                        drawn.Width==1280 && preview.Width==960 && other.Api==first,"window isolation");
                    double? progress = version==9 && point!="end" ? point=="middle" ? .5 : 0 : null;
                    CheckProbe(drawn.Transition?.Progress==progress && preview.Transition?.Progress==progress,"transition phase");
                    if (progress==null) CheckProbe(main.Frozen==0 && other.Frozen==0,"stale transition");
                    CheckProbe(drawn.Commands.IsEmpty==(version==10) && main.Uploads==3 && other.Uploads==3,"resource ownership");
                    if (live && point == "publication" && version is 1 or 3 or 7 or 10)
                    {
                        WritePng(folder,$"player-{version}",main.Pixels!,1280,720);
                        WritePng(folder,$"preview-{version}",other.Pixels!,960,540);
                    }
                    string signature = Signature(drawn);
                    CheckProbe(signature==Signature(preview),"preview commands");
                    if (live)
                    {
                        commands.Add(signature);
                        var effect = point is "publication" or "start" ? x.Effects : PresentationEffects.None;
                        deliveries.Add(new { version,point,effects=effect.ToString(),progress,menu=x.State.ReturnToMenu,
                            api=main.Api.ToString(),draws=drawn.Commands.Length });
                    }
                    else CheckProbe(commands[pictures]==signature,"replay commands");
                    foreach (var target in new[]{main,other})
                    {
                        var bytes = target.Pixels!;
                        if (live) archive.Write(bytes);
                        else
                        {
                            byte[] recorded = new byte[bytes.Length];
                            archive.ReadExactly(recorded);
                            if (version==10) CheckProbe(recorded.SequenceEqual(bytes),"menu replay");
                            else RequirePixels(recorded,bytes);
                        }
                    }
                    if (!live) pictures++;
                    if (live && version==9 && point=="middle")
                    {
                        CheckProbe(frame.Resize(1,Window(frame).Resize(1280,720),theme,resources),"draft redraw");
                        CheckProbe(frame.Resize(2,Window(frame).Resize(960,540),theme,resources),"draft restore");
                        RequirePixels(frozen,Window(frame).Pixels!);
                        ClosePending(frame,single,small,source);
                        CheckProbe(!game.Paint(style,bound) && !scene.Paint(style,bound),"duplicate submission");
                    }
                    Pump();
                }
            }
        }
        CheckProbe(archive.Position==archive.Length && pictures==13 && reads==41,"replay totals");
        CheckProbe(Window(game).Api==(mode=="auto" ? OutputMode.OpenGL : first),"final API");
        scene.Dispose();
        game.Dispose();
        CheckProbe(log.Balanced && faults.Count==0,"leaked resources");
        File.WriteAllText(Path.Combine(folder,"commands.json"),JsonSerializer.Serialize(commands));
        File.WriteAllText(Path.Combine(folder,"live.json"),JsonSerializer.Serialize(new
        {
            mode,deliveries,repairs,pictures,reads,effects=once.Select(e=>e.ToString()),game.Attempts,
            log.Created,log.Released,log.Balanced
        },new JsonSerializerOptions { WriteIndented=true, Converters={new System.Text.Json.Serialization.JsonStringEnumConverter()} }));

        PresentationUpdate Accept(SceneSession session,long id,int version,PresentationArea area,RuntimeSnapshot input)
        {
            var update = session.ConfirmAsync(id,version,area,_=>{ reads++; return Task.FromResult(input); })
                .GetAwaiter().GetResult()!.Value;
            var retry = session.ConfirmAsync(id,version,area,_=>throw new InvalidOperationException("duplicate read"))
                .GetAwaiter().GetResult()!.Value;
            CheckProbe(retry.Effects==PresentationEffects.None && ReferenceEquals(update.State,retry.State),"duplicate event");
            return update;
        }
    }

    private static SessionCommand.Choose ClickAnswer(SurfaceHost host, LidaraDialogue ui, int index)
    {
        var current = host.Dialogue ?? throw new InvalidOperationException("No submitted choice");
        var node = ui.Frame!.Value.Nodes.Single(n => n.Key == $"answer-{index}");
        var box = current.Projection.Pixels(UiDrawing.RectOf(node.Visible));
        double x = box.X + box.Width / 2, y = box.Y + box.Height / 2;
        CheckProbe(ui.Press(current,x,y), "visible answer");
        var command = ui.Release(current,x,y) ?? throw new InvalidOperationException("Missing choice");
        CheckProbe(!ui.Press(current,x,y) && ui.Release(current,x,y) == null, "duplicate choice");
        return command;
    }

    private static void CheckSnapshot(RuntimeSnapshot expected,RuntimeSnapshot actual,bool preview,int version)
    {
        JsonNode Project(RuntimeSnapshot snapshot)
        {
            var node = JsonSerializer.SerializeToNode(snapshot)!;
            // A local editor VM disables plugins and host services. Compare
            // all game data while excluding only the role-specific API entries.
            if (preview && node["Variables"]?["Globals"] is JsonObject globals)
            {
                globals.Remove("require");
                if (globals["kne"] is JsonObject api)
                    foreach (var key in new[] { "before_text","download","http_get","is_editor","is_player","on",
                        "register_block","register_group","register_palette","speak" }) api.Remove(key);
            }
            return node;
        }
        var a = Project(expected);
        var b = Project(actual);
        CheckProbe(a.AsObject().Count==b.AsObject().Count,"snapshot fields");
        foreach (var item in a.AsObject())
            CheckProbe(JsonNode.DeepEquals(item.Value,b[item.Key]),$"snapshot {version} preview={preview} {item.Key}");
    }

    private static void CheckInvalidData(SurfaceHost host,SceneResources resources,ImmutableDictionary<string,string> files,
        ImageSource source,ImageLoader loader)
    {
        int initial = host.Attempts.Count;
        var current = (RecoveryWindow)host.Active!;
        try
        {
            using var invalid = loader.LoadAsync(source with
            {
                Request=source.Request with { Width=5, Key=new("bad",1) }
            },default).GetAwaiter().GetResult();
            throw new InvalidOperationException("Bad image accepted");
        }
        catch (InvalidDataException ex) when (ex.Message.Contains("dimensions")) { }
        var cache = new ProjectShaderCache();
        var key = "game/lines.kneshader";
        var state = SceneSnapshot.Empty with { Shaders=[key] };
        try
        {
            cache.Prepare(resources,state,files.SetItem(key,"{"));
            throw new InvalidOperationException("Bad program accepted");
        }
        catch (InvalidDataException ex) when (ex.Message.Contains(key)) { }
        var batch = cache.Prepare(resources,state,files);
        var kernel = batch.Kernels.Single();
        current.CheckCompilation(kernel);
        CheckProbe(host.Attempts.Count==initial && host.Active==current,"data fault replaced output");
    }

    private static void ClosePending(SurfaceHost window,SceneSession session,PresentationArea area,ImageSource source)
    {
        // The worker is deliberately still decoding when the tab closes.
        // Its result must not publish into this or a later session.
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var loader = new ImageLoader(new(),(_,token) =>
        {
            started.SetResult();
            return Task.Delay(Timeout.Infinite,token).ContinueWith<Pixels>(
                _=>throw new OperationCanceledException(token),TaskScheduler.Default);
        });
        var late = new TaskCompletionSource<RuntimeSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var last = session.Current!.Snapshot;
        var pending = session.ConfirmAsync(window.BeginPlayback(),1,area,_=>late.Task,window.Closing);
        var decode = loader.LoadAsync(source,window.Closing);
        started.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        window.RequestClose();
        window.Dispose();
        late.SetResult(last);
        CheckProbe(pending.GetAwaiter().GetResult()==null && session.Current==null,"late preview");
        try { using var unexpected = decode.GetAwaiter().GetResult(); throw new InvalidDataException("late upload"); }
        catch (OperationCanceledException) { }
        CheckProbe(SpinWait.SpinUntil(()=>loader.Stats is { Jobs:0,Reserved:0 },TimeSpan.FromSeconds(5)),"decode leak");
    }
}
