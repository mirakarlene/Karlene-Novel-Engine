// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using KNE;
using KNE.Graphics.Abstractions;
using KNE.Player.UI;
using Kne.GraphicsPrototype.Adapter;
using KNE.Rendering;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe partial class SceneProbe
{
    internal static int Recovery(string[] args)
    {
        int? adapter = null;
        if (args is [_, "vk", _, _, _, var index])
        {
            adapter = int.Parse(index,CultureInfo.InvariantCulture);
            args = args[..^1];
        }
        if (args is not [_, "vk" or "gl" or "auto", _, _, _])
            throw new ArgumentException("recover vk|gl|auto shader-directory new-output scenario");
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string folder = Path.GetFullPath(args[3]), scenario = args[4];
        if (Directory.Exists(folder)) throw new IOException("Use a new folder");
        Directory.CreateDirectory(folder);
        var mode = args[1] switch { "vk" => OutputMode.Vulkan, "gl" => OutputMode.OpenGL, _ => OutputMode.Auto };
        var first = mode == OutputMode.Auto ? OutputMode.Vulkan : mode;
        string shaders = args[2];
        if (File.ReadAllText(Path.Combine(shaders, "Scene.frag")) != ControlShaders.Source())
            throw new InvalidDataException("Stale shader");
        var (assets, baseResources, theme) = LoadScene(pump: false);
        var resources = baseResources with { Programs = baseResources.Programs.Add("game/negative.kneshader",
            RecordedScene.Control("Cmotion")) };
        var records = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
            "Cmotion", "session.json")));
        var states = Enumerable.Range(1, records.GetArrayLength()).Select(i => RecordedScene.Snapshot(records, i)).ToArray();
        var log = new AllocationLog();
        var buffer = new CaptureBuffer();
        var faults = new Queue<string>();
        var attempts = new List<Attempt>();
        var results = new List<object>();
        using var process = Process.GetCurrentProcess();
        int reads = 0, sessions = 0, cycles = 0, displays = 0;
        bool lifetime = Environment.GetEnvironmentVariable("KNE_DEVICE_LIFETIME") == "1"
            && scenario is "fresh" or "reopen" or "restart" or "surfaces";
        bool memory = lifetime && Environment.GetEnvironmentVariable("KNE_ADAPTER_MEMORY") == "1";
        void SampleAdapters(int cycle, string phase)
        {
            if (memory) AdapterMemory.Record(folder, phase, cycle, log.Created.GetValueOrDefault("chain"));
        }
        SampleAdapters(0, "before");
        var costs = new List<string> { "cycle,openTicks,playTicks" };
        void Census(int cycle, string phase)
        {
            // PSS and WDDM counters can perturb timing. Read them only at
            // fixed boundaries, outside opening and the two publications.
            if (!lifetime || cycle is not (1 or 5 or 30 or 60 or 90)) return;
            SampleHost(folder, $"{phase}-{cycle}");
            SampleAdapters(cycle, phase);
            Console.WriteLine($"snapshot={cycle} phase={phase}" + HandleSample.Read());
        }
        int threadsBefore = process.Threads.Count;
        var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        var video = new SdlVideo();
        int status = 0;
        try
        {
            displays = SdlVideo.Displays;
            bool resizeSeries = scenario is "surfaces" or "exact";
            bool reuse = scenario is "restart" or "paired" or "bounded" || resizeSeries;
            bool validateSlot = scenario is "reopen-checked" or "reopen-loss";
            bool reopen = validateSlot || scenario is "fresh" or "reopen";
            using var slot = validateSlot || scenario == "reopen" ? new VulkanDeviceSlot() : null;
            bool measure = reuse || scenario is "fresh" or "reopen" or "devices" or "stress";
            int total = scenario switch { "fresh" or "reopen" => 90, "reopen-checked" or "reopen-loss" => 3, "cycles" => 10, "stress" => 30, "restart" or "paired" or "surfaces" or "exact" or "devices" or "bounded" => 90, _ => 1 };
            // The font collection lives with the host, not with a device or
            // process. Even a failed replacement cannot dispose borrowed glyphs.
            using var retainedText = reuse ? new SceneTypography(folder) : null;
            var stream = new SceneSession();
            IFrameOutput Create(OutputMode api, CancellationToken token, SceneTypography typography) =>
                new RecoveryWindow(api, new(token, faults, api, log, buffer, !measure, scenario == "exact") { AdapterIndex = adapter }, typography, shaders, assets, 1280, 720, slot: slot);
            using var retained = reuse ? new SurfaceHost(stream, mode, (api, token) => Create(api, token, retainedText!)) : null;
            retained?.Open([]);
            using var companion = scenario == "paired"
                ? new SurfaceHost(stream, mode, (api,token) => Create(api,token,retainedText!)) : null;
            companion?.Open([]);
            void Measure(int cycle)
            {
                process.Refresh();
                Console.WriteLine($"cycles={cycle} balanced={log.Balanced} handles={process.HandleCount} threads={process.Threads.Count} ws={process.WorkingSet64} private={process.PrivateMemorySize64} allocated={GC.GetTotalAllocatedBytes()} managed={GC.GetTotalMemory(false)} gen2={GC.CollectionCount(2)}");
            }

            for (int i = 1; i <= total; i++)
            {
                Pump();
                if (scenario.StartsWith("start-")) faults.Enqueue($"{first}/{scenario[6..]}");
                if (scenario == "both") { faults.Enqueue("Vulkan/device"); faults.Enqueue("OpenGL/context"); }
                var session = reuse ? stream : new SceneSession();
                using var text = reuse ? null : new SceneTypography(folder);
                var owner = retained ?? new SurfaceHost(session, mode, (api, token) => Create(api, token, text!));
                RecoveryWindow Current() => (RecoveryWindow)owner.Active!;
                try
                {
                    long started = lifetime ? Now() : 0;
                    if (!reuse) owner.Open([]);
                    long opened = lifetime ? Now() : 0;
                    var generation = owner.BeginSession();
                    sessions++;
                    void Confirm(int version)
                    {
                        var update = session.ConfirmAsync(generation, version, new("ru", 1280, 720),
                            _ => { reads++; return Task.FromResult(states[version-1]); }).GetAwaiter().GetResult()!.Value;
                        Console.WriteLine($"session={generation} version={version} effects={update.Effects}");
                    }
                    Confirm(1);
                    owner.Paint(theme, resources);
                    var stale = owner.Surface!;
                    var old = stale.Prepare(Current().View, TimeSpan.Zero, theme, resources)!;
                    Confirm(2);
                    owner.Elapsed = TimeSpan.FromMilliseconds(125);
                    owner.Draft = "draft";
                    owner.Paint(theme, resources);
                    var original = Current().Pixels!;
                    if (lifetime)
                    {
                        costs.Add($"{i},{opened-started},{Now()-opened}");
                        Census(i,"playing");
                    }
                    var before = CaptureBuffer.Size(ref buffer.Reference, original.Length);
                    original.CopyTo(before, 0);
                    var snapshot = session.Current;
                    var firstSurface = Current().Last!.Id.Surface;
                    int originalDraws = Current().Draws;
                    if (companion != null)
                    {
                        companion.Elapsed = owner.Elapsed;
                        companion.Paint(theme,resources);
                        RequirePixels(before,((RecoveryWindow)companion.Active!).Pixels!);
                    }
                    else if (scenario == "reopen-loss" && i == 2)
                    {
                        faults.Enqueue("Vulkan/submitted");
                        owner.Paint(theme, resources);
                        CheckProbe(Current().Last!.Id.Surface != firstSurface, "lost device returned to slot");
                    }
                    else if (scenario == "bounded")
                    {
                        // Lose each successive Vulkan device, even though its
                        // previous replay succeeded. Continue on the reserve.
                        if (Current().Api == OutputMode.Vulkan)
                        {
                            faults.Enqueue("Vulkan/device-lost");
                            owner.Paint(theme, resources);
                        }
                        CheckProbe(Current().Api == (i <= SurfaceHost.VulkanRecoveryLimit
                            ? OutputMode.Vulkan : OutputMode.OpenGL), "Unexpected recovery limit");
                    }
                    else if (resizeSeries)
                    {
                        // Equal pixel counts isolate target reconstruction from
                        // resizing the managed diagnostic readback arrays.
                        var originalTarget = Current();
                        owner.Resize(i * 2, originalTarget.Resize(1200, 768), theme, resources);
                        if (i == 1) WritePng(folder, "alternate", originalTarget.Pixels!, 1200, 768);
                        owner.Resize(i * 2 + 1, originalTarget.Resize(1280, 720), theme, resources);
                        CheckProbe(Current() == originalTarget && Current().Last!.Id.Surface != firstSurface, "Target churn");
                    }
                    else if (scenario == "resize-switch")
                    {
                        var changed = Current().Resize(997, 563);
                        owner.Resize(1, changed, theme, resources);
                        var expected = Current().Pixels!.ToArray();
                        faults.Enqueue("Vulkan/submitted");
                        for (int j = 0; j < SurfaceHost.VulkanRecoveryLimit; j++) faults.Enqueue("Vulkan/text");
                        owner.Paint(theme, resources);
                        CheckProbe(Current().View == changed, "Lost extent across switch");
                        RequirePixels(expected, Current().Pixels!);
                        owner.Resize(2, Current().Resize(1280, 720), theme, resources);
                    }
                    else if (scenario == "resize")
                    {
                        CheckSizes(owner, theme, resources);
                    }
                    else if (scenario == "windows")
                    {
                        using (var second = new SurfaceHost(session, mode, (api, token) => Create(api, token, text!)) { Elapsed = owner.Elapsed })
                        {
                            second.Open([]);
                            second.Paint(theme, resources);
                            RequirePixels(before, ((RecoveryWindow)second.Active!).Pixels!);
                            attempts.AddRange(second.Attempts);
                        }
                        owner.Paint(theme, resources);
                    }
                    else if (scenario == "surface-switch")
                    {
                        faults.Enqueue("Vulkan/acquire-surface");
                        faults.Enqueue("Vulkan/rebuild");
                        owner.Paint(theme, resources);
                    }
                    else if (scenario == "switch" || scenario == "exhaust")
                    {
                        faults.Enqueue($"{first}/submitted");
                        int failures = first == OutputMode.Vulkan ? SurfaceHost.VulkanRecoveryLimit : 1;
                        for (int j = 0; j < failures; j++) faults.Enqueue($"{first}/text");
                        if (scenario == "exhaust" && mode == OutputMode.Auto) faults.Enqueue("OpenGL/ready");
                        owner.Paint(theme, resources);
                    }
                    else if (scenario is "cycles" or "stress" or "devices" || scenario.StartsWith("loss-"))
                    {
                        string point = scenario is "cycles" or "stress" or "devices" ? "submitted" : scenario[5..];
                        faults.Enqueue($"{first}/{point}");
                        owner.Paint(theme, resources);
                        if (point.EndsWith("-suboptimal"))
                        {
                            CheckProbe(Current().RefreshPending && Current().Draws == originalDraws + 1 &&
                                Current().Last!.Id.Surface == firstSurface, "Did not finish suboptimal image");
                            owner.Paint(theme, resources);
                        }
                    }
                    else if (!reuse && !reopen && scenario != "normal" && !scenario.StartsWith("start-"))
                        throw new ArgumentException("Unknown recovery test");

                    var active = Current();
                    if (!reuse && !reopen && scenario != "windows" && scenario != "normal" && !scenario.StartsWith("start-"))
                        CheckProbe(active.Last!.Id.Surface != firstSurface, "No new surface");
                    CheckProbe(!stale.TryPresent(old) && ReferenceEquals(snapshot, session.Current) &&
                        active.Last!.Id.Publication == 2 && active.Last.Time == owner.Elapsed &&
                        owner.Draft == "draft" && reads == 2*i && !active.RefreshPending, "Replay contract");
                    RequirePixels(before, active.Pixels!);
                    if (i == 1) Save(folder, "restored", active.Pixels!);
                    results.Add(new { cycle = i, active.Api, firstSurface, frame = active.Last!.Id, active.View, active.Last.Time });
                    if (scenario == "normal") VerifyMovement(active);
                    if (slot != null && i < total) active.ReuseOnClose();
                    // Last live sample and post-close sample are distinct.
                    if (reuse && i == total) Measure(i);
                }
                finally
                {
                    if (!reuse || i == total)
                    {
                        if (companion != null)
                        {
                            attempts.AddRange(companion.Attempts);
                            companion.Dispose();
                        }
                        attempts.AddRange(owner.Attempts);
                        owner.Dispose();
                    }
                }
                if (reopen)
                {
                    int extra = scenario == "reopen-loss" && i >= 2 ? 1 : 0;
                    CheckProbe(log.Created["window"] == i + extra && log.Created["surface"] == i + extra &&
                        log.Created["chain"] == i + extra && log.Created["device"] == (slot == null ? i : 1 + extra),
                        "unexpected window or device reuse");
                }
                CheckProbe(((reuse || slot != null) && i < total || log.Balanced) && faults.Count == 0, "Unreleased resource or unconsumed fault");
                cycles++;
                Census(cycles,reuse && cycles < total ? "retained" : "closed");
                if (adapter != null || scenario == "paired" || cycles is 1 or 5 or 10 or 20 or 30 or 60 or 90) Measure(cycles);
            }
        }
        catch (OutputUnavailable) { status = 2; }
        catch (Exception ex) { Console.Error.WriteLine(ex); status = 1; }
        finally { video.Dispose(); }
        if (memory && status == 0) AdapterMemory.AfterClose(folder, cycles, log.Created["chain"]);
        process.Refresh();
        var report = new { mode, scenario, sessions, reads, displays, attempts, results, cycles,
            log.Created, log.Released, log.Lifetimes, log.Balanced, faults = faults.Count, threadsBefore, threadsAfter = process.Threads.Count };
        string json = JsonSerializer.Serialize(report, options);
        File.WriteAllText(Path.Combine(folder, "report.json"), json);
        if (lifetime) File.WriteAllLines(Path.Combine(folder, "lifetime.csv"), costs);
        Console.WriteLine(json);
        return log.Balanced && faults.Count == 0 ? status : 1;
    }

    // The WGC colour probe can repeat at an extremum. Independently check
    // 60 different phases on the actual GPU target before desktop conversion.
    // These synchronous captures are confined to the untimed normal case.
    private static void VerifyMovement(RecoveryWindow output)
    {
        var strip = new Rect(0, 0, 64, 8);
        var pixels = new byte[64 * 8 * 4];
        int tick = 0;
        foreach (var sample in Json("controls.json").GetProperty("movement").EnumerateArray())
        {
            var time = TimeSpan.FromMicroseconds(sample.GetProperty("timeUs").GetInt32());
            int x = (int)Math.Round(time.TotalSeconds * 60);
            CheckProbe(x == tick && x == sample.GetProperty("x").GetInt32(), "Incorrect movement phase");
            var frame = new DrawingFrame(new(1, 1, 1, ++tick), new(0, 0, 1, 1), time,
                FramePlan.Compose([
                    new(strip, strip, new Rectangle(0xFF000000)),
                    new(new(x, 0, 3, 8), strip, new Rectangle(0xFFFFFFFF))
                ], ResourceTable.Empty)) { Width = 1280, Height = 720 };
            output.Present(frame);
            for (int row = 0; row < 8; row++)
                output.Pixels!.AsSpan(row * 1280 * 4, 64 * 4).CopyTo(pixels.AsSpan(row * 64 * 4));
            var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pixels));
            CheckProbe(digest == sample.GetProperty("digest").GetString(), $"Movement raster {x}");
        }
        CheckProbe(tick == 60, "Incomplete movement strip");
        Console.WriteLine($"movement={tick} exact");
    }

    private static void RequirePixels(byte[] before, byte[] after)
    {
        CheckProbe(before.Length == after.Length, "Wrong restored extent");
        int range = 0;
        for (int i = 0; i < before.Length; i++)
        {
            if (Math.Abs(before[i] - after[i]) > 1) throw new InvalidDataException("Changed restored pixel " + i/4);
            if (after[i] != 0 && after[i] != 255) range++;
        }
        CheckProbe(range > 10000, "Empty scene");
    }

    private static void CheckProbe(bool ok, string step)
    {
        if (!ok) throw new InvalidDataException(step);
    }

    private static void CheckSizes(SurfaceHost owner, SceneTheme theme, SceneResources resources)
    {
        var target = (RecoveryWindow)owner.Active!;
        long seq = 0;
        foreach (var (w,h) in new[] { (1200,768), (1280,720), (1920,1080), (1440,810), (1536,1152), (1024,768), (997,563), (0,0), (1280,720) })
        {
            var view = target.Resize(w, h);
            bool updated = owner.Resize(++seq, view, theme, resources);
            if (w == 0)
            {
                int count = target.Draws;
                CheckProbe(!updated && !owner.Paint(theme, resources) && count == target.Draws, "Minimized draw");
                Console.WriteLine("minimized=True submitted=0");
                var latest = target.Restore();
                CheckProbe(owner.Resize(++seq, latest, theme, resources), "No restored frame");
                continue;
            }
            CheckProbe(updated && ReferenceEquals(owner.Active, target) &&
                !owner.Resize(++seq, view, theme, resources) && !owner.Resize(seq - 1, default, theme, resources), "Stale resize");
            var point = view.ToPixels(1120, 410);
            int x = (int)point.X, y = (int)point.Y;
            int width = (int)Math.Round(view.Width * view.DpiX);
            var pixel = target.Pixels!;
            CheckProbe(pixel[(width*y+x)*4+2] > 135, "Missing actor");
            var left = view.ToPixels(185, 541.6);
            var right = view.ToPixels(335, 575);
            int ink = 0;
            for (int row = (int)left.Y; row < (int)right.Y; row++)
                for (int col = (int)left.X; col < (int)right.X; col++)
                    if (pixel[(row*width+col)*4+2] > 130) ink++;
            CheckProbe(ink > 20, "Missing projected text");
            var logical = view.ToLogical(x / view.DpiX, y / view.DpiY);
            CheckProbe(Math.Abs(logical.X-1120)*view.RasterScale <= 1.01 && Math.Abs(logical.Y-410)*view.RasterScale <= 1.01,
                "Pointer does not round trip");
            if (view.Top > 1) CheckProbe(pixel[0] == 0 && pixel[1] == 0 && pixel[2] == 0, "Letterbox");
            Console.WriteLine($"size={w}x{h} dpi={view.DpiX*96} dip={view.Width:F2}x{view.Height:F2} actor=ok");
        }
    }
}
