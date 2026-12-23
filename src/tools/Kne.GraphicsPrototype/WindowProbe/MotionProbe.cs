// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using KNE;
using KNE.Graphics.Abstractions;
using Kne.GraphicsPrototype.Adapter;
using KNE.Rendering;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe partial class SceneProbe
{
    private readonly record struct Tick(long Frame, string Phase, long Start, long Prepared, long Submitted, long End,
        long Wait, long Acquire, long Record, long Present, double ShaderMs);

    private static long Stamp(long timestamp) => (long)(timestamp * (10_000_000d / Stopwatch.Frequency));
    private static long Now() => Stamp(Stopwatch.GetTimestamp());

    private static void Play(SdlWindow window, ISceneOutput gpu, SkiaLayer layer, SceneTheme theme, SceneResources resources,
        string folder, string mode, string? observer, float white, float hz, Dictionary<Asset, Pixels> assets, float rasterScale, bool paired)
    {
        bool verify = mode == "verify";
        var session = new SceneSession();
        using var surface = new SceneSurface(session, gpu);
        var timing = gpu.Timing!;
        var viewport = new GameViewport(1280, 720, rasterScale, rasterScale);
        var samples = new List<Tick>(1024);
        var inputs = new List<object>();
        var deliveries = new List<object>();
        long ready = 0, idle = 0, trigger = 0, published = 0, warm = 0, start = 0, end = 0;
        var schedule = new FrameSchedule(60);
        using var process = Process.GetCurrentProcess();
        var memory = new List<object>();
        void Mark(string point)
        {
            // Keep WDDM enumeration out of the ten-second steady interval.
            long? Usage(string kind) => GpuMemory.Read(kind).TryGetValue(process.Id, out var value) ? value : null;
            bool sample = paired && point is ("dialogue" or "effect" or "end");
            process.Refresh();
            memory.Add(new { point, at = Now(), ws = process.WorkingSet64, priv = process.PrivateMemorySize64,
                allocated = GC.GetTotalAllocatedBytes(), cpuMs = process.TotalProcessorTime.TotalMilliseconds,
                dedicated = sample ? Usage("Dedicated") : null, shared = sample ? Usage("Shared") : null,
                gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2) });
        }
        JsonElement JsonMotion() => JsonSerializer.Deserialize<JsonElement>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Cmotion", "session.json")));
        var scale = window.Scale;
        // The two recorded sessions each advance once before the effect.
        // Like RollbackButton, the first footer action becomes available
        // after that previous dialogue has entered the history.
        var withHistory = theme with { Footer = theme.Footer.SetItem(0,theme.Footer[0] with { Enabled = true }) };
        var currentTheme = theme;
        var current = resources;
        int reads = 0;

        void Draw(TimeSpan phase, string section, string? capture = null)
        {
            long begin = Stopwatch.GetTimestamp();
            var frame = surface.Prepare(viewport, phase, currentTheme, current)!;
            long prepared = Stopwatch.GetTimestamp();
            if (capture != null)
            {
                inputs.Add(new { capture, timing.RasterHeight, timing.CaptureScale, frame.Id, frame.Time, frame.Projection, commands = frame.Commands.Select(d =>
                    new { d.Bounds, d.Clip, Kind = d.Paint.GetType().Name, Paint = (object)d.Paint }).ToArray() });
                gpu.Capture = pixels =>
                {
                    if (section == "clear")
                    {
                        for (int i = 0; i < pixels.Length; i += 4)
                            if ((pixels[i] | pixels[i+1] | pixels[i+2]) != 0 || pixels[i+3] != 255)
                                throw new InvalidDataException("Residual pixels");
                    }
                    Save(folder, capture, pixels);
                };
            }
            timing.Trace.Frame = frame.Id.Frame;
            if (!surface.TryPresent(frame)) throw new InvalidOperationException("Stale frame");
            long returned = Stopwatch.GetTimestamp();
            var t = gpu.LastTicks;
            samples.Add(new(frame.Id.Frame, section, begin, prepared, timing.Submitted, returned,
                t.Wait, t.Acquire, t.Submit, t.Present, phase.TotalMilliseconds));
            gpu.Capture = null;
        }

        foreach (var scene in verify ? new[] { "C", "Cmotion" } : ["Cmotion"])
        {
            var operation = RecordedScene.Control(scene);
            current = resources with { Programs = resources.Programs.Add("game/negative.kneshader", operation) };
            long generation = session.BeginSession();
            JsonElement Read(string file) => JsonSerializer.Deserialize<JsonElement>(
                File.ReadAllText(Path.Combine(AppContext.BaseDirectory, scene, file)));
            var records = Read("session.json");
            var snapshots = Enumerable.Range(1, records.GetArrayLength()).Select(i => RecordedScene.Snapshot(records, i)).ToArray();
            void Confirm(int version)
            {
                var update = session.ConfirmAsync(generation, version, new("ru", 1280, 720),
                    _ => { reads++; return Task.FromResult(snapshots[version - 1]); }).GetAwaiter().GetResult()!.Value;
                currentTheme = version == 2 ? withHistory : theme;
                deliveries.Add(new { scene, version, update.Effects });
                if (version == 3 && (!update.State.ReturnToMenu || !update.Effects.HasFlag(PresentationEffects.Clear)))
                    throw new InvalidDataException("Expected return and clear");
            }

            if (verify)
            {
                var manifest = Read("scene.json");
                var client = manifest.GetProperty("clientDip");
                var reference = new GameViewport(client[0].GetDouble(), client[1].GetDouble(), 1, 1);
                int confirmed = 0;
                foreach (var item in manifest.GetProperty("frames").EnumerateArray())
                {
                    Pump();
                    int version = item.GetProperty("version").GetInt32();
                    if (version != confirmed) Confirm(confirmed = version);
                    string name = scene + "-" + item.GetProperty("name").GetString();
                    var time = TimeSpan.FromMilliseconds(item.GetProperty("shaderMs").Deserialize<int?>() ?? 0);
                    Draw(time, version == 3 ? "clear" : "fixed", name);
                    if (version != 2) continue;
                    // Match SceneShaderPresenter's truncation at device DPI.
                    // The PNG client itself was captured at 96 DPI.
                    double dpi = manifest.GetProperty("dpi")[0].GetDouble() / 96;
                    timing.CaptureScale = reference.Scale * dpi;
                    timing.RasterHeight = (int)(720 * timing.CaptureScale.Value);
                    // Keep the native control graph at 1:1 above. For a DPI
                    // projection run the same graph through the live project
                    // pipeline, including its offscreen texture and resolve.
                    const string key = "game/negative.kneshader";
                    string graph = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "C", "negative.kneshader"));
                    if (operation.UsesTime) graph = graph.Replace("ShaderInvert","ShaderScanlines");
                    var batch = new ProjectShaderCache().Prepare(resources,snapshots[version-1].Visuals,
                        ImmutableDictionary<string,string>.Empty.Add(key,graph));
                    if (batch.Kernels.Length != 1 || !layer.Effects.Publish(batch.Kernels,gpu is VulkanOutput,
                        resources.Format,()=>true)) throw new InvalidDataException("Missing projected filter");
                    var control = current;
                    current = batch.Resources;
                    viewport = reference;
                    Draw(time, "projection", "projected-" + name);
                    current = control;
                    viewport = new(1280, 720, 1, 1);
                    timing.CaptureScale = null;
                    timing.RasterHeight = 720;
                }
                continue;
            }

            // The observer is a separate process. Its QPC timestamps and the
            // host's event times use the same Windows 100 ns time base.
            Confirm(1);
            schedule.Request(TimeSpan.Zero, generation, 1, viewport, current.Revision, false);
            Draw(TimeSpan.Zero, "dialogue");
            Mark("dialogue");
            using var watcher = observer == null ? null : StartObserver(window, observer, folder);
            try
            {
                ready = Now();
                void WaitStatic(long until)
                {
                    while (Now() < until)
                    {
                        if (SdlVideo.Wait(25) is not bool dirty) continue;
                        if (schedule.Request(TimeSpan.Zero, generation, 1, viewport, current.Revision, false, dirty))
                            Draw(TimeSpan.Zero, "restored");
                    }
                }
                WaitStatic(ready + 7_500_000);
                Mark("ready");
                idle = Now();
                if (mode != "first") WaitStatic(idle + 100_000_000);
                Mark("trigger");
                trigger = Now();
                Confirm(2);
                schedule.Request(TimeSpan.Zero, generation, 2, viewport, current.Revision, true);
                Draw(TimeSpan.Zero, "effect");
                published = Stamp(timing.Submitted);
                Mark("effect");
                warm = Now();
                start = warm + 20_000_000;
                end = mode == "first" ? warm + 7_500_000 : start + 100_000_000;
                long epoch = Stopwatch.GetTimestamp();
                var clock = new CompositorClock();
                bool measured = false;
                while (Now() < end)
                {
                    Pump();
                    if (!measured && Now() >= start)
                    {
                        Mark("motion");
                        measured = true;
                    }
                    TimeSpan elapsed = Stopwatch.GetElapsedTime(epoch);
                    if (schedule.Request(elapsed, generation, 2, viewport, current.Revision, true))
                        Draw(elapsed, Now() < start ? "warm" : "motion");
                    else
                    {
                        long ticks = clock.Align(Stamp(epoch)+schedule.Deadline.Ticks,Now())-Now();
                        if (ticks > 0) SdlVideo.Delay(ticks);
                    }
                }
                Mark("end");
            }
            finally
            {
                if (watcher != null)
                {
                    File.WriteAllText(Path.Combine(folder, "observer.stop"), "");
                    if (!watcher.WaitForExit(5000)) { watcher.Kill(); throw new TimeoutException("WGC stop"); }
                    if (watcher.ExitCode != 0) throw new IOException("WGC failed");
                }
            }
            Confirm(3);
            Draw(TimeSpan.Zero, "clear");
        }

        gpu.Drain();
        timing.Trace.Save(folder, verify);
        if (timing.Uploads != 2 || reads != (verify ? 6 : 3) || samples.Count != timing.Milliseconds.Count)
            throw new InvalidDataException("Uploads, deliveries or timestamps");
        File.WriteAllBytes(Path.Combine(folder, "input.json"), JsonSerializer.SerializeToUtf8Bytes(new
        {
            mode, white, hz, scale, viewport, theme, deliveries, inputs, snapshots = JsonMotion(), assets = assets.Select(pair =>
                new { pair.Key, pair.Value.Width, pair.Value.Height, pair.Value.Rgba }), shader = ControlShaders.Source()
        }));
        File.WriteAllBytes(Path.Combine(folder, "events.json"), JsonSerializer.SerializeToUtf8Bytes(new
        {
            ready, idle, trigger, published, warm, start, end, memory, schedule.Missed, timing.Uploads, timing.Bytes, reads
        }));
        double Ms(long ticks) => ticks * 1000d / Stopwatch.Frequency;
        File.WriteAllLines(Path.Combine(folder, "ticks.csv"), samples.Select(t =>
            $"{t.Frame},{t.Phase},{Stamp(t.Start)},{t.ShaderMs:F4},{Ms(t.Prepared-t.Start):F4},{Ms(t.Wait):F4},{Ms(t.Acquire):F4},{Ms(t.Record):F4},{timing.Milliseconds[t.Frame]:F4},{Stamp(t.Submitted)},{Ms(t.Present):F4},{Stamp(t.End)}")
            .Prepend("frame,phase,start100ns,shaderMs,prepare,fence,acquire,recordSubmit,gpu,submitted100ns,present,end100ns"));
        Console.WriteLine($"Cmotion reads={reads} frames={samples.Count} missed={schedule.Missed} uploads={timing.Uploads} bytes={timing.Bytes}");
    }

    private static Process StartObserver(SdlWindow window, string observer, string folder, bool track = false, bool stamp = false)
    {
        nint hwnd = window.Hwnd;
        var info = new ProcessStartInfo(observer)
        {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            ArgumentList = { hwnd.ToString(), Environment.ProcessId.ToString(), folder }
        };
        if (track) info.ArgumentList.Add("--track");
        if (stamp) info.ArgumentList.Add("--stamp");
        var process = Process.Start(info)!;
        try
        {
            var clock = Stopwatch.StartNew();
            while (!File.Exists(Path.Combine(folder, "observer.ready")))
            {
                if (process.HasExited || clock.ElapsedMilliseconds > 7000) throw new IOException("WGC startup");
                Pump();
                Thread.Sleep(10);
            }
            return process;
        }
        catch
        {
            if (!process.HasExited) process.Kill();
            process.Dispose();
            throw;
        }
    }
}
