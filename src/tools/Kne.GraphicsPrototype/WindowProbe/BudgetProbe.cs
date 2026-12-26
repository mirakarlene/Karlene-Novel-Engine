// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime;
using System.Text.Json;
using SkiaSharp;
using KNE;
using KNE.Graphics.Abstractions;
using KNE.Rendering;
using KNE.Player.UI;
using Kne.GraphicsPrototype.Adapter;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static partial class SceneProbe
{
    // Both live playback and the timed route own this bounded CPU job.
    // A failed window open must cancel it without masking the device fault.
    private sealed class OpeningGraph : IDisposable
    {
        private readonly CancellationTokenSource stop = new();
        private readonly Task<ProjectShaderCache> pending;
        internal long Elapsed { get; private set; }

        internal OpeningGraph(SceneResources resources, string path, ImmutableDictionary<string,string> files)
        {
            long begin = Now();
            pending = Prepare();
            async Task<ProjectShaderCache> Prepare()
            {
                var result = await ProjectShaderCache.PrepareFirstAsync(resources, path, files, stop.Token).ConfigureAwait(false);
                Elapsed = Now() - begin;
                return result.Cache;
            }
        }

        internal ProjectShaderCache Complete() => pending.GetAwaiter().GetResult();

        public void Dispose()
        {
            stop.Cancel();
            stop.Dispose();
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    // Keep ETW process-scoped and out of opening/upload CPU measurements.
    // The test runner supplies the pinned PresentMon executable explicitly.
    private static Process? MonitorPlayer(string folder, int seconds)
    {
        if (Environment.GetEnvironmentVariable("KNE_BUDGET_PM") is not { Length: >0 } path) return null;
        using var file = File.OpenRead(path);
        if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file)) !=
            "809C339627136CB618B1C702A330045614D90BED42A9A4C74F0D817D8142845A")
            throw new InvalidDataException("Expected PresentMon 2.6.1 x64");
        return Process.Start(new ProcessStartInfo(path)
        {
            UseShellExecute=false, CreateNoWindow=true, RedirectStandardError=true, RedirectStandardOutput=true,
            ArgumentList = { "--process_id", Environment.ProcessId.ToString(), "--session_name", "KNE-" + Environment.ProcessId,
                "--timed", (seconds+5).ToString(), "--terminate_after_timed", "--no_console_stats",
                "--no_track_input", "--v1_metrics", "--qpc_time", "--output_file", Path.Combine(folder,"present.csv") }
        }) ?? throw new IOException("Unable to start PresentMon");
    }

    // Keep the approved Lua publications and aspect ratios. Expand only
    // the three resident images in the explicit bandwidth experiment.
    private static SceneResources ExpandTextures(Dictionary<Asset,Pixels> assets, SceneResources resources)
    {
        var images = resources.Images.ToBuilder();
        foreach (var key in assets.Keys.ToArray())
        {
            var input = assets[key];
            int scale = key.Id switch { "actor" => 192, "bg" => 320, "night" => 384,
                _ => throw new InvalidDataException(key.Id) };
            int w = checked((int)input.Width * scale), h = checked((int)input.Height * scale);
            byte[] data = new byte[checked(w*h*4)];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int source = (y/scale*(int)input.Width + x/scale)*4;
                input.Rgba.AsSpan(source,4).CopyTo(data.AsSpan((y*w+x)*4));
            }
            assets[key] = new((uint)w,(uint)h,data);
            string path = "game/" + key.Id + ".png";
            images[path] = images[path] with { Width=w, Height=h };
        }
        return resources with { Images=images.ToImmutable() };
    }

    // One foreground player. Neither an editor VM nor readback of the
    // displayed scene belongs in a frame-time comparison with WPF.
    private static void Budget(TextWriter protocol,string mode,string shaders,string folder,
        Dictionary<Asset,Pixels> assets,SceneResources resources,SceneTheme theme,
        ImmutableDictionary<string,string> files,JsonElement samples,SceneTypography typography,
        long started,bool live,long clientStart,Task? preparation)
    {
        long decoded = Now();
        var stream = new SceneSession();
        var log = new AllocationLog();
        var faults = new Queue<string>();
        bool profile = mode == "vk" && Environment.GetEnvironmentVariable("KNE_BUDGET_PASSES") == "1";
        bool batch = mode == "vk" && Environment.GetEnvironmentVariable("KNE_BUDGET_BATCH") == "1";
        bool large = Environment.GetEnvironmentVariable("KNE_BUDGET_TEXTURES") == "large";
        if (large) resources = ExpandTextures(assets, resources);
        var timing = new GpuSamples { RasterHeight=1024, ProfilePasses=profile, BatchOpening=batch };
        var route = mode switch { "vk"=>OutputMode.Vulkan, "gl"=>OutputMode.OpenGL, "reserve"=>OutputMode.Auto,
            _=>throw new ArgumentException(mode) };
        if (route==OutputMode.Auto) faults.Enqueue("Vulkan/borrow");
        uint? preferredImages = Environment.GetEnvironmentVariable("KNE_BUDGET_IMAGES") switch
        {
            null or "" => null, "2" => 2u, "3" => 3u,
            _ => throw new ArgumentException("Expected 2 or 3 FIFO images")
        };
        var opens = new List<long>();
        int? adapter = int.TryParse(Environment.GetEnvironmentVariable("KNE_BUDGET_ADAPTER"), out var ordinal) ? ordinal : null;
        using var player = new SurfaceHost(stream,route,(api,token)=>
        {
            opens.Add(Now()-started);
            return new RecoveryWindow(api,new(token,faults,api,log,new(),false) { PreferredImages = preferredImages, AdapterIndex = adapter },typography,shaders,
                assets,1898,1024,diagnostic:false,controls:false,timing:api==OutputMode.Vulkan && mode=="reserve" ? null : timing);
        });
        // Keep the 6.9 renderer as the control on exactly the same host.
        // Both paths share the session, clock, shaders and drawable extent.
        using var ui = Environment.GetEnvironmentVariable("KNE_BUDGET_UI") == "lidara"
            ? player.CreateDialogue() : null;
        int seconds = int.Parse(Environment.GetEnvironmentVariable("KNE_BUDGET_SECONDS") ?? "10");
        if (seconds is < 1 or > 90) throw new ArgumentOutOfRangeException(nameof(seconds));
        var frames = new List<Tick>(60*(seconds+5));
        timing.Milliseconds.EnsureCapacity(frames.Capacity);
        var commands = new List<object>();
        var cache = new ProjectShaderCache();
        var area = new PresentationArea("ru",1280,720);
        string? observe = Environment.GetEnvironmentVariable("KNE_BUDGET_OBSERVER");
        SampleHost(folder,"before");
        long opening = Now();
        bool warm = preparation != null;
        // The host supplies one known entry point, without inspecting
        // future snapshots. Never send a GPU object to the worker thread.
        string? hint = Environment.GetEnvironmentVariable("KNE_BUDGET_FIRST");
        long tail = 0;
        using var pending = string.IsNullOrEmpty(hint) ? null : new OpeningGraph(resources, hint, files);
        player.Open([]);
        preparation?.GetAwaiter().GetResult();
        if (pending != null)
        {
            long wait = Now();
            cache = pending.Complete();
            tail = Now() - wait;
        }
        long hintTicks = pending?.Elapsed ?? 0;
        long ready = Now();
        var window = (RecoveryWindow)player.Active!;
        int initialDownloads = timing.Trace.Downloads;
        var trackedWindow = (large || profile || batch || Environment.GetEnvironmentVariable("KNE_BUDGET_PM") != null)
            ? window.Handle.Hwnd : 0;
        var inactive = new List<int>();
        CheckProbe(window.Api==(mode=="vk"?OutputMode.Vulkan:OutputMode.OpenGL) && faults.Count==0,"budget selection");
        CheckProbe(window.Handle.Pixels()==(1898,1024),"unexpected drawable extent");
        bool stamp = Environment.GetEnvironmentVariable("KNE_BUDGET_STAMP") == "1";
        using var marker = stamp ? new SKPaint { IsAntialias = false } : null;
        var phases = stamp ? new Dictionary<int, long>() : null;
        if (stamp)
        {
            // Fixed 1898 x 1024 diagnostic client. A tall stripe tolerates
            // the caption height included in WGC's centre row. The first
            // byte detects cropping or scaling errors in the observer.
            window.DiagnosticOverlay = (canvas, frame) =>
            {
                int code = 0xA50000 | checked((ushort)frame);
                for (int bit = 0; bit < 24; bit++)
                {
                    marker!.Color = (code & (1 << bit)) != 0 ? SKColors.White : SKColors.Black;
                    canvas.DrawRect(949 - 12 + bit, 448, 1, 128, marker);
                }
            };
        }
        // Preserve the control readback separately. Any later capture fails.
        int checks = timing.Trace.Captures;
        int motionHits = 0;
        long generation = 0, trigger = 0, published = 0, start = 0, end = 0;
        var style = theme;
        var bound = resources;
        static double Ms(long value) => value * 1000d / Stopwatch.Frequency;
        using var process = Process.GetCurrentProcess();
        var memory = new List<object>();
        void Mark(string point)
        {
            process.Refresh();
            memory.Add(new { point, at=Now()-started, ws=process.WorkingSet64, priv=process.PrivateMemorySize64,
                allocated=GC.GetTotalAllocatedBytes(), cpuMs=process.TotalProcessorTime.TotalMilliseconds,
                handles=process.HandleCount, ui=ui?.Statistics, layout=ui?.Layout,
                resources=window.Device.Resources.Stats,gen0=GC.CollectionCount(0), gen1=GC.CollectionCount(1), gen2=GC.CollectionCount(2) });
        }
        void Draw(string phase)
        {
            long begin = Stopwatch.GetTimestamp();
            if (!player.Paint(style,bound)) return;
            long returned = Stopwatch.GetTimestamp();
            if (trackedWindow != 0 && GetForegroundWindow() != trackedWindow) inactive.Add(window.Draws);
            phases?.Add(window.Draws, window.Last!.Time.Ticks);
            var ticks = window.Device.LastTicks;
            frames.Add(new(window.Draws,phase,begin,window.PrepareEnd,timing.Submitted,returned,
                ticks.Wait,ticks.Acquire,ticks.Submit,ticks.Present,Ms(window.CompileEnd-window.PrepareEnd)));
        }
        bool traceClock = Environment.GetEnvironmentVariable("KNE_BUDGET_CLOCK") == "1";
        int? phasePercent = traceClock ? int.Parse(Environment.GetEnvironmentVariable("KNE_BUDGET_PHASE") ?? "50") : null;
        if (phasePercent is < 0 or >= 100) throw new ArgumentOutOfRangeException(nameof(phasePercent));
        var clock = new CompositorClock { DiagnosticPhase = phasePercent };
        var scans = traceClock ? new List<(int frame,long now,long blank,long wake)>(frames.Capacity) : null;
        long epoch = Now();
        void Animate(long until,string phase)
        {
            while (Now()<until)
            {
                Pump();
                player.Elapsed = TimeSpan.FromTicks(Now()-epoch);
                Draw(phase);
                long now = Now();
                long wake = player.Deadline is {} due ? clock.Align(epoch+due.Ticks,now) : until;
                scans?.Add((window.Draws, now, clock.Cadence.Blank, wake));
                long remaining = Math.Min(until,wake)-Now();
                if (remaining>0) SdlVideo.Delay(Math.Min(remaining,200000));
            }
        }
        // A separate cold-start diagnostic. Warm up the counter accessors
        // before the first measurement and exclude background JIT activity.
        bool measureJit = Environment.GetEnvironmentVariable("KNE_BUDGET_JIT") == "1";
        static (TimeSpan Time, long Methods) ReadJit() =>
            (JitInfo.GetCompilationTime(currentThread: true), JitInfo.GetCompiledMethodCount(currentThread: true));
        if (measureJit) _ = ReadJit();
        using var monitor = MonitorPlayer(folder, seconds);
        var errors = monitor?.StandardError.ReadToEndAsync();
        var messages = monitor?.StandardOutput.ReadToEndAsync();
        if (live) protocol.WriteLine("ready");
        for (int version=1;version<=10;version++)
        {
            if (version is 1 or 8)
            {
                generation = player.BeginPlayback(typography.Engine, dialogue:ui);
                epoch = Now();
                if (version==8) style = theme with
                {
                    Footer = [.. theme.Footer.Select(c=>c.Text=="Загрузить" ? c with { Enabled=true } : c)]
                };
            }
            var expected = RecordedScene.Snapshot(samples,version);
            using var watcher = version==6 && observe!=null ? StartObserver(window.Handle,observe,folder,stamp:stamp) : null;
            try
            {
                if (version==6 && observe!=null)
                {
                    // Phase sweeps skip the ten-second idle measurement.
                    // They must not be used as full acceptance runs.
                    long until=Now()+(traceClock ? 7_500_000 : 107_500_000);
                    while (Now()<until) { Pump(); Thread.Sleep(10); }
                }
                var state = expected;
                var previousJit = measureJit ? ReadJit() : default;
                long request = Now();
                if (live)
                {
                    protocol.WriteLine(version switch
                    {
                        1=>"start",4=>"choose 2",7=>"advance+save",8=>"load",_=>"advance"
                    });
                    var reply = JsonSerializer.Deserialize<JsonElement>(Console.ReadLine() ?? throw new EndOfStreamException());
                    CheckProbe(reply.GetProperty("version").GetInt32()==version,"publication sequence");
                    state = reply.GetProperty("player").Deserialize<RuntimeSnapshot>()!;
                }
                long received = Now();
                var update = stream.ConfirmAsync(generation,version,area,_=>Task.FromResult(state)).GetAwaiter().GetResult()!.Value;
                long confirmed = Now();
                bound = cache.Prepare(resources,state.Visuals,files).Resources;
                long prepared = Now();
                player.Elapsed = TimeSpan.FromTicks(Now()-epoch);
                int prior = window.Draws;
                Draw("step"+version);
                long returned = Now();
                var jit = measureJit ? ReadJit() : default;
                CheckProbe(window.Draws==prior+1 && window.Last!.Id.Publication==version,"stale presentation");
                long sent = Stamp(timing.Submitted);
                commands.Add(new { version, reply=received-request, confirm=confirmed-received, graph=prepared-confirmed,
                    sinceStart=returned-clientStart, submit=sent-request, paint=returned-request, events=update.Effects.ToString(), count=window.Last!.Commands.Length,
                    jitMs=measureJit ? (jit.Time-previousJit.Time).TotalMilliseconds : (double?)null,
                    methods=measureJit ? jit.Methods-previousJit.Methods : (long?)null,
                    ui=ui?.Statistics, layout=ui?.Layout });
                CheckSnapshot(expected,state,false,version);
                if (version is 1 or 6 or 7 or 8 or 10) SampleHost(folder,"step"+version);
                if (version==2) Animate(Now()+2_500_000,"move");
                if (version==6)
                {
                    trigger=request;
                    published=sent;
                    Animate(Now()+20_000_000,"warm");
                    int warmHits = window.Device.Resources.SourceHits;
                    var stable = ui?.Layout;
                    Mark("start");
                    start=Now();
                    end=start+seconds*10_000_000L;
                    // Bracket long playback without sampling WDDM in the loop.
                    for (int slice=10;slice<seconds;slice+=10)
                    {
                        Animate(start+slice*10_000_000L,"motion");
                        Mark("second"+slice);
                    }
                    Animate(end,"motion");
                    Mark("end");
                    CheckProbe(stable == ui?.Layout, "shader motion rebuilt static UI");
                    motionHits = window.Device.Resources.SourceHits - warmHits;
                    SampleHost(folder,"effectEnd");
                    if (watcher!=null)
                    {
                        Thread.Sleep(400);
                        File.WriteAllText(Path.Combine(folder,"observer.stop"),"");
                        if (!watcher.WaitForExit(5000) || watcher.ExitCode!=0) throw new IOException("WGC failed");
                    }
                }
                if (version==9)
                {
                    CheckProbe(player.InTransition,"transition not entered");
                    Mark("transition");
                    SampleHost(folder,"transition");
                    Animate(Now()+2_000_000,"wipe");
                    CheckProbe(!player.InTransition && window.Frozen==0,"transition not released");
                }
            }
            finally
            {
                if (watcher!=null && !watcher.HasExited) { watcher.Kill(); watcher.WaitForExit(); }
            }
        }
        window.Device.Drain();
        if (monitor != null)
        {
            CheckProbe(monitor.WaitForExit(15000), "PresentMon timeout");
            string report = errors!.GetAwaiter().GetResult() + messages!.GetAwaiter().GetResult();
            if (monitor.ExitCode != 0 || report.Contains("lost", StringComparison.OrdinalIgnoreCase) ||
                report.Contains("error:", StringComparison.OrdinalIgnoreCase)) throw new IOException(report);
        }
        if (profile)
        {
            var detail = frames.Select(t => new { t.Frame, t.Phase, gpu=timing.Milliseconds[t.Frame],
                stages=timing.Passes[t.Frame] }).ToArray();
            File.WriteAllText(Path.Combine(folder,"passes.json"),JsonSerializer.Serialize(new
            {
                uploads=timing.Transfers.Select(s => new { s.Bytes, s.Ms }), detail
            }));
        }
        CheckProbe(window.Uploads==3 && window.Device.Capture==null && checks==timing.Trace.Captures &&
            initialDownloads==timing.Trace.Downloads &&
            log.Created["window"]==opens.Count && stream.Current!.ReturnToMenu,"unexpected transfer or recovery");
        var view = window.View;
        var stats = window.Device.Resources.Stats;
        int sourceHits = window.Device.Resources.SourceHits;
        // The animated filter changes every frame, its input stays fixed during motion.
        CheckProbe(motionHits == frames.Count(f => f.Phase == "motion"), "static shader input redrawn");
        if (ui != null) CheckProbe(ui.Layout.Commands > 0, "missing Lidara UI commands");
        ui?.Dispose();
        player.Dispose();
        SampleHost(folder,"closed");
        CheckProbe(log.Balanced && frames.Count>seconds*10,"unbalanced or stalled");
        long Offset(long at) => Stamp(at)-start;
        var raw = frames.Select(t=>new { t.Frame,t.Phase, begin=Offset(t.Start),sent=Offset(t.Submitted),
            returned=Offset(t.End),layout=Ms(t.Prepared-t.Start),compile=t.ShaderMs,wait=Ms(t.Wait),acquire=Ms(t.Acquire),
            record=Ms(t.Record),present=Ms(t.Present),gpu=timing.Milliseconds[t.Frame] });
        if (scans != null)
            File.WriteAllLines(Path.Combine(folder, "clock.csv"), scans.Select(s => $"{s.frame},{s.now},{s.blank},{s.wake}"));
        File.WriteAllText(Path.Combine(folder,"budget.json"),JsonSerializer.Serialize(new
        {
            mode,live,lidara=ui!=null,warm,phases,phasePercent,preferredImages,seconds,view,opens,clock.Samples,clock.Period,decodeAndSetup=decoded-started,open=ready-opening,commands,memory,raw,
            hint,adapter,hintTicks,tail,clientReady=ready-clientStart,skSL=Ms(window.FirstCompileTicks),ganesh=Ms(timing.FirstFilterTicks),
            profile,batch,large,inactive,frequency=Stopwatch.Frequency,timing.UploadSubmissions,uploadMs=Ms(timing.UploadTicks),uploadWaitMs=Ms(timing.UploadWaitTicks),
            start,end,trigger,published,checks,stats,sourceHits,motionHits,timing.Uploads, log.Balanced
        }));
    }
}
