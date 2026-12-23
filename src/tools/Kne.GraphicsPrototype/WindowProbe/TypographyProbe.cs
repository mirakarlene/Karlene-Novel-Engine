// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using KNE.Graphics.Abstractions;
using SkiaSharp;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe partial class SceneProbe
{
    private sealed class PaintFailure : Exception;

    internal static int TypeCheck(string[] args)
    {
        if (args is not ["typecheck", "vk" or "gl", var root]) throw new ArgumentException("typecheck vk|gl root");
        bool vk = args[1] == "vk";
        string folder = Directory.CreateDirectory(Path.Combine(root, args[1])).FullName;
        using var video = new SdlVideo();
        using var window = new SdlWindow("KNE 6.5", vk, 1280, 720);
        using var font = new SceneTypography(folder);
        var engine = font.Engine;
        string? fail = null;
        using var layer = new SkiaLayer(font, (draw, _) =>
        {
            if (draw.Layer == fail) throw new PaintFailure();
        });
        var request = new SurfaceRequest(1280, 720, Validation: vk, Readback: true);
        using ISceneOutput gpu = vk ? new VulkanOutput(window, request, layer: layer) : new GlOutput(window, request, layer: layer);
        Asset bg = new("background", 1), icon = new("icon", 1), program = new("negative", 1);
        var table = new ResourceTable("prototype", 1,
            new[] { bg, icon }.ToImmutableDictionary(a => a, a => new TextureRequest(a, 1, 1, default)), [program]);
        gpu.Initialize(new Dictionary<Asset, Pixels>
        {
            [bg] = new(1, 1, [16, 32, 48, 255]),
            [icon] = new(1, 1, [255, 0, 0, 255])
        }, ControlShaders.For(vk ? root : null, true));
        var uploads = gpu.Resources.Stats.Uploads;
        var gap = new Text("A B", "Segoe UI", "ru", 20, 400, 0xFFFFFFFF, []);
        var spaced = gap with { Spans = [new TextSpan(0, 3, 400, false, 20, 0xFFFFFFFF) { Spacing = 3 }] };
        double spacingDelta = engine.Measure(new(0, 0, 500, 40), spaced).Lines[0].Advance - engine.Measure(new(0, 0, 500, 40), gap).Lines[0].Advance;
        CheckProbe(Math.Abs(spacingDelta - 6) < .001, "cross-word spacing");
        Rect full = new(0, 0, 1280, 720), box = new(80, 60, 430, 200);
        Text label = new("Альфа  e\u0301  первый второй третий\nТекст", "Segoe UI", "ru", 32, 400, 0xFFFFFFFF,
            [new(1, 3, 700, false, 32, 0xFF00FFFF)]);
        Text top = new("Поверх", "Segoe UI", "ru", 32, 400, 0xFFFFFFFF, []);
        var metrics = engine.Measure(box, label);
        CheckProbe(metrics.Lines.Length >= 3, "word wrap");
        var combined = metrics.Clusters.Single(h => h.Start == 7);
        CheckProbe(combined.Length == 2, "combining mark");
        Projection dpi = new(11, 7, 1.5, 1.5);
        var px = dpi.Pixels(combined.Bounds with { X = box.X + combined.Bounds.X, Y = box.Y + combined.Bounds.Y });
        CheckProbe(metrics.Hit(new(box, full, label), dpi, px.X + 1, px.Y + 1) == combined, "hit index");
        CheckProbe(metrics.Hit(new(box, full, label with { Length = 8 }), dpi, px.X + 1, px.Y + 1) == null, "hidden cluster");
        CheckProbe(metrics.Hit(new(box, new(0, 0, 1, 1), label), dpi, px.X + 1, px.Y + 1) == null, "clip");
        int shapes = engine.Shapes;
        CheckProbe(engine.Measure(box with { X = 120 }, label with { Argb = 0xFF00FF00, Spans = [.. label.Spans] }) == metrics, "colour");
        var narrow = engine.Measure(box with { Width = 230 }, label);
        CheckProbe(narrow.Lines.Length > metrics.Lines.Length && shapes == engine.Shapes, "rewrap without shaping");

        long number = 0;
        DrawingFrame Make(int count, bool timed = false)
        {
            var commands = FramePlan.Compose([
                new(full,full,new Image(bg)),
                new(box,full,label with { Length=count },Layer:"before"),
                new(new(600,60,150,80),full,new Image(icon)),
                new(new(610,70,50,45),full,new Rectangle(0xFF0000FF)),
                new(full,full,new ApplyProgram(program,timed ? "movingScene" : "invertScene","scene",[],[],timed),
                    Blend:BlendMode.Replace),
                new(new(80,330,350,60),full,top,Layer:"after"),
                new(new(600,330,150,80),full,new Image(icon)),
                new(new(610,340,50,45),full,new Rectangle(0xFF0000FF))
            ], table);
            return new(new(1, 1, 1, ++number), new(0, 0, 1, 1), TimeSpan.FromMilliseconds(125), commands)
            { Width = 1280, Height = 720 };
        }

        byte[] Capture(int count, bool timed = false)
        {
            byte[] data = [];
            gpu.Capture = p => data = p;
            try { gpu.Present(Make(count, timed)); }
            finally { gpu.Capture = null; }
            CheckProbe(data.Length == 1280 * 720 * 4, "readback");
            return data;
        }

        var first = Capture(0);
        int layouts = engine.Layouts;
        shapes = engine.Shapes;
        for (int i = 1; i <= label.Length; i++)
        {
            gpu.Present(Make(i));
            CheckProbe(ReferenceEquals(metrics, engine.Measure(box, label with { Length = i })), "reveal layout");
        }
        CheckProbe(engine.Layouts == layouts && engine.Shapes == shapes, "reveal cache");
        int blobs = engine.Blobs, masks = engine.MaskBuilds;
        CheckProbe(masks > 0 && engine.CachedMaskBytes is > 0 and <= 8388608, "Windows glyph masks");
        var last = Capture(label.Length);
        CheckProbe(blobs == engine.Blobs && masks == engine.MaskBuilds, "draw cache");
        CheckProbe(!first.SequenceEqual(last), "reveal pixels");
        void Pixel(int x, int y, int r, int g, int b)
        {
            int p = (y * 1280 + x) * 4;
            CheckProbe(last[p] == b && last[p + 1] == g && last[p + 2] == r, $"order {x},{y}");
        }
        Pixel(590, 60, 239, 223, 207);
        Pixel(700, 80, 0, 255, 255);
        Pixel(630, 80, 255, 255, 0);
        Pixel(700, 350, 255, 0, 0);
        Pixel(630, 350, 0, 0, 255);
        int under = 0, over = 0;
        for (int x = 80; x < 440; x++)
            for (int y = 0; y < 60; y++)
            {
                if (last[4 * ((60 + y) * 1280 + x)] < 40) under++;
                if (last[4 * ((330 + y) * 1280 + x)] > 245) over++;
            }
        CheckProbe(under > 20 && over > 20, "glyphs on both sides of filter");

        // Inject after actual glyph drawing in each pass. The same device,
        // frame slot, text atlas and borrowed targets must remain reusable.
        foreach (string part in new[] { "before", "after" })
        {
            fail = part;
            try { gpu.Present(Make(label.Length)); throw new InvalidDataException("Missed injected failure"); }
            catch (PaintFailure) { fail = null; }
            CheckProbe(last.SequenceEqual(Capture(label.Length)), "exception recovery " + part);
        }
        int worst = 0;
        void Compare(string name, byte[] pixels)
        {
            WritePng(folder, name, pixels, 1280, 720);
            if (vk) return;
            using var png = SKBitmap.Decode(Path.Combine(root, "vk", name + ".png"));
            using var reference = png.Copy(SKColorType.Bgra8888);
            var expected = reference.GetPixelSpan();
            for (int i = 0; i < pixels.Length; i += 4)
                worst = Math.Max(worst, SceneComparison.Delta(expected, pixels, i));
            CheckProbe(worst <= 1, $"{name} max={worst}");
        }
        Compare("hidden", first);
        Compare("revealed", last);
        Compare("animated", Capture(label.Length, true));
        // Drop imported wrappers and rebind the same resident resources.
        gpu.Replace(table.Textures.Values.ToArray(), new Dictionary<Asset, Pixels>(), default);
        CheckProbe(last.SequenceEqual(Capture(label.Length)), "reimport after publication");
        gpu.Drain();
        CheckProbe(gpu.Resources.Stats.Uploads == uploads, "background upload");
        Console.WriteLine($"typecheck {args[1]} ticks={label.Length} shapeDelta=0 layoutDelta=0 uploadDelta=0 recovery=2 max={worst}");
        return 0;
    }
}
