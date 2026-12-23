// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using KNE.Graphics.Abstractions;
using Kne.GraphicsPrototype.Adapter;
using KNE;
using KNE.Rendering;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe partial class SceneProbe
{
    // Intrusive, single-use staircase. WDDM queries are intentionally outside
    // both the elapsed interval and the separate observed pacing experiment.
    internal static int Cost(string[] args)
    {
        if (args is not [_, "gl" or "fp16" or "sdr", "colorspace" or "base" or "small" or "two" or "clear" or "msaa"
            or "direct" or "target" or "lazy" or "late-program", _, _])
            throw new ArgumentException("cost api variant shaderDirectory newDirectory");

        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string api = args[1], variant = args[2], folder = args[4];
        bool vk = api != "gl", clear = variant is "clear" or "msaa" or "colorspace", native = variant is "direct" or "target";
        if ((variant == "colorspace" && api != "sdr") || (variant == "msaa" && vk) || (native && api != "sdr") || (!vk && variant == "two"))
            throw new ArgumentException("Unsupported device experiment");
        if (Directory.Exists(folder)) throw new IOException(folder);
        Directory.CreateDirectory(folder);
        using var process = Process.GetCurrentProcess();
        var samples = new List<object>();
        long previous = Now();
        long? ws = null, priv = null, video = null, shared = null;
        long? Usage(string kind) => GpuMemory.Read(kind).TryGetValue(process.Id, out var value) ? value : null;
        void Mark(string point, ulong? owned = null)
        {
            long at = Now();
            process.Refresh();
            long nextWs = process.WorkingSet64, nextPrivate = process.PrivateMemorySize64;
            long? nextVideo = Usage("Dedicated"), nextShared = Usage("Shared");
            samples.Add(new
            {
                point, at, ms = (at - previous) / 10000d, ws = nextWs, priv = nextPrivate,
                dedicated = nextVideo, shared = nextShared, owned, handles = process.HandleCount,
                dWs = nextWs - ws, dPriv = nextPrivate - priv, dVideo = nextVideo - video, dShared = nextShared - shared,
                allocated = GC.GetTotalAllocatedBytes(), gen0 = GC.CollectionCount(0),
                gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2)
            });
            (ws, priv, video, shared) = (nextWs, nextPrivate, nextVideo, nextShared);
            previous = Now();
        }

        Mark("host");
        SurfaceInfo info;
        float scale, white, hz;
        using (var sdl = new SdlVideo())
        {
            Mark("video");
            scale = variant == "small" ? 1 : SdlVideo.PrimaryScale;
            int w = (int)Math.Round(1280 * scale), h = (int)Math.Round(720 * scale);
            int msaa = variant == "msaa" ? 4 : 0;
            using var window = new SdlWindow("KNE 6.2", vk, w, h, samples: msaa);
            if (window.Pixels() != (w, h)) throw new InvalidOperationException("Unexpected client size");
            hz = window.Refresh();
            white = api == "fp16" ? window.White : 1;
            if (api == "fp16" && white <= 1) throw new NotSupportedException("No extended white");
            Mark("window");

            var request = new SurfaceRequest(w, h, Scene: !clear, White: white, PreferredImages: variant == "two" ? 2u : 0,
                Samples: msaa, EnableColorSpace: variant == "colorspace", ForceTarget: variant == "target", DeferredProgram: variant == "late-program",
                DeferredText: variant == "lazy", Sample: Mark);
            using var typography = clear || native ? null : new SceneTypography(Fixture("scene.json"), folder);
            using var layer = typography == null ? null : new SkiaLayer(typography, (_, _) => { });
            if (layer != null) Mark("fonts");
            var timing = new GpuSamples { RasterHeight = h };
            using ISceneOutput gpu = vk
                ? new VulkanOutput(window, request, layer: layer) { Timing = timing }
                : new GlOutput(window, request, layer: layer) { Timing = timing };
            info = gpu.Info;
            if (clear)
            {
                ((IOutput)gpu).Show(true);
                Mark("clear");
            }
            else
            {
                var (assets, resources, theme) = LoadScene();
                Mark("decode");
                var pair = ControlShaders.For(vk ? args[3] : null, true);
                Mark("program");
                gpu.Initialize(assets, pair);
                if (native)
                {
                    Rect full = new(0, 0, 1280, 720);
                    var frame = new DrawingFrame(new(1, 1, 1, 1), new(0, 0, scale, scale), default,
                        FramePlan.Compose([new(full, full, new Rectangle(0xFF0040FF))], ResourceTable.Empty))
                        { Width = w, Height = h };
                    gpu.Present(frame);
                    gpu.Drain();
                    Mark("quad");
                }
                else
                {
                    var session = new SceneSession();
                    using var surface = new SceneSurface(session, gpu);
                    long generation = session.BeginSession();
                    var records = JsonSerializer.Deserialize<JsonElement>(
                        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Cmotion", "session.json")));
                    resources = resources with { Programs = resources.Programs.Add("game/negative.kneshader", RecordedScene.Control("Cmotion")) };
                    for (int version = 1; version <= 2; version++)
                    {
                        var snapshot = RecordedScene.Snapshot(records, version);
                        session.ConfirmAsync(generation, version, new("ru", 1280, 720), _ => Task.FromResult(snapshot)).GetAwaiter().GetResult();
                        for (int i = 0; i < (version == 1 ? 1 : 61); i++)
                        {
                            SdlVideo.Pump();
                            var frame = surface.Prepare(new(1280, 720, scale, scale), TimeSpan.FromSeconds(i / 60d), theme, resources)!;
                            if (version == 1) Mark("layout");
                            if (!surface.TryPresent(frame)) throw new InvalidOperationException("Stale frame");
                            if (i == 0) Mark(version == 1 ? "dialogue" : "effect");
                        }
                    }
                    gpu.Drain();
                    Mark("end");
                    if (timing.Trace.Captures != 0 || timing.Uploads != 2 || timing.Milliseconds.Count != 62)
                        throw new InvalidDataException("Unexpected readback, upload or frame count");
                }
            }
        }
        Mark("closed");
        File.WriteAllBytes(Path.Combine(folder, "cost.json"), JsonSerializer.SerializeToUtf8Bytes(
            new { api, variant, scale, white, hz, info, samples }));
        return 0;
    }
}
