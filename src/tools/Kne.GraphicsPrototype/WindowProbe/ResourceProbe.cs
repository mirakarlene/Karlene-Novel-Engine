// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using System.Text.Json;
using KNE.Graphics.Abstractions;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe partial class SceneProbe
{
    internal static int Resources(string[] args)
    {
        if (args is not ["resources", "vk" or "gl" or "exact", var root, var manifest])
            throw new ArgumentException("resources vk|exact|gl shader-directory manifest");
        bool vk = args[1] != "gl";
        var config = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(manifest));
        var limits = config.GetProperty("Limits").Deserialize<MemoryLimits>()!;
        int cycles = config.GetProperty("Cycles").GetInt32();
        string folder = Directory.CreateDirectory(Path.Combine(root, args[1])).FullName;
        using var video = new SdlVideo();
        using var window = new SdlWindow("KNE 6.3", vk, 1280, 720);
        var request = new SurfaceRequest(1280, 720, Validation: vk, Readback: true, ForceTarget: true, Limits: limits, ExactSize: args[1] == "exact");
        using ISceneOutput gpu = vk ? new VulkanOutput(window, request) : new GlOutput(window, request);
        var cache = gpu.Resources;
        using var loader = new ImageLoader(limits);
        using var publication = new TexturePublication(gpu, loader);
        var original = Sources();
        var loads = original.Select(s => loader.LoadAsync(s, default)).ToArray();
        try
        {
            Task.WhenAll(loads).GetAwaiter().GetResult();
            gpu.Initialize(original.Zip(loads).ToDictionary(p => p.First.Request.Key, p => p.Second.Result.Value),
                ControlShaders.For(vk ? root : null, true));
        }
        finally { foreach (var task in loads) if (task.IsCompletedSuccessfully) task.Result.Dispose(); }

        var log = new List<object>();
        void Sample(string point)
        {
            var s = loader.Stats;
            SampleHost(folder, point);
            log.Add(new { point, s.Reads, s.Decodes, s.Reserved, s.Peak, s.Busiest, s.Jobs, cache.Stats });
        }

        void Set(ImageSource[] snapshot)
        {
            using var batch = publication.Begin(snapshot);
            while (!batch.Ready.IsCompleted) { Pump(); Thread.Sleep(1); }
            batch.Commit();
        }

        long number = 0;
        DrawingFrame Frame(ImageSource[] snapshot)
        {
            var catalog = new ResourceTable("prototype", snapshot[0].Request.Key.Revision,
                snapshot.ToImmutableDictionary(s => s.Request.Key, s => s.Request), []);
            Rect left = new(0,0,640,720), right = new(640,0,640,720);
            var plan = FramePlan.Compose([new(left,left,new Image(snapshot[0].Request.Key)),
                new(right,right,new Image(snapshot[1].Request.Key))], catalog);
            return new(new(1, catalog.Revision, 1, ++number), new(0,0,1,1), default, plan)
                { Width = 1280, Height = 720 };
        }

        byte[] Capture(ImageSource[] snapshot)
        {
            byte[] data = [];
            gpu.Capture = pixels => data = pixels;
            gpu.Present(Frame(snapshot));
            gpu.Capture = null;
            CheckProbe(data.Length == 1280 * 720 * 4, "No diagnostic pixels");
            return data;
        }

        var first = Capture(original);
        Sample("active");
        for (int i = 0; i < 60; i++) { Set(original); gpu.Present(Frame(original)); }
        CheckProbe(loader.Stats.Reads == 2 && loader.Stats.Decodes == 2 && cache.Stats.Uploads == 2, "Warm transfers");
        Sample("warm");

        // Replace the actor on an isolated copy. The background keeps its
        // physical identity even though the entire publication advances.
        string copy = Path.Combine(folder, "actor.png");
        File.Copy(original[1].Path, copy);
        File.Copy(original[0].Path, copy, true);
        ImageSource[] next =
        [
            original[0] with { Request = original[0].Request with { Key = new("bg", 2), ContentRevision = 1 } },
            new(new(new("actor", 2), 4, 4, default), copy, original[0].EncodedBytes)
        ];
        Set(next);
        var second = Capture(next);
        CheckProbe(loader.Stats.Reads == 3 && loader.Stats.Decodes == 3 && cache.Stats.Uploads == 3, "Selective reload");
        CheckProbe(!first.SequenceEqual(second), "Changed file did not affect pixels");
        for (int y = 0; y < 720; y++)
            CheckProbe(first.AsSpan(y * 5120, 2560).SequenceEqual(second.AsSpan(y * 5120, 2560)), "Background changed");
        try { gpu.Present(Frame(original)); throw new InvalidOperationException("Stale draw accepted"); }
        catch (InvalidDataException) { }
        Sample("replaced");

        var bad = next[1] with { Request = next[1].Request with { ContentRevision = 3 }, Path = copy + ".missing" };
        try { Set([next[0], bad]); throw new InvalidOperationException("Missing file accepted"); }
        catch (FileNotFoundException) { }
        RequirePixels(second, Capture(next));
        using var stale = publication.Begin(next);
        Set(original);
        try { stale.Commit(); throw new InvalidOperationException("Stale replacement"); }
        catch (ObjectDisposedException) { }
        RequirePixels(first, Capture(original));
        CheckProbe(cache.Stats.Uploads == 3 && loader.Stats.Reads == 3, "Idle cache miss");

        void Resize(int w, int h)
        {
            window.Resize(w, h);
            CheckProbe(window.Pixels() == (w, h), "Unexpected size");
            gpu.Rebuild(w, h, OutputLoss.Outdated);
        }
        for (int i = 1; i <= cycles; i++)
        {
            Resize(1200, 768);
            Resize(1280, 720);
            gpu.Present(Frame(original));
            if (i == 1 || i == cycles) Sample("cycle" + i);
        }
        int slots = vk ? 2 : 1;
        CheckProbe(cache.Stats.TargetCreates == 2 * slots && cache.Stats.TargetHits == (cycles * 2 - 1) * slots, "Target churn");
        gpu.Drain();
        cache.Trim(0);
        RequirePixels(first, Capture(original));
        CheckProbe(cache.Stats.Idle == 0 && cache.Stats.Owners == slots + 2, "Active resources evicted");
        Sample("trim");
        Set(next);
        RequirePixels(second, Capture(next));
        CheckProbe(cache.Stats.Uploads == 4 && loader.Stats.Reads == 4, "Reload after eviction");
        publication.Dispose();
        gpu.Dispose();
        CheckProbe(cache.Stats is { Owners: 0, Textures: 0, Targets: 0 } && loader.Stats.Reserved == 0, "Live resources");
        Sample("closed");
        File.WriteAllText(Path.Combine(folder, "resources.json"), JsonSerializer.Serialize(log, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
}
