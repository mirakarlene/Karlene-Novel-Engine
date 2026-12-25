// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using System.Text.Json;
using SkiaSharp;
using KNE;
using KNE.Graphics.Abstractions;
using KNE.Rendering;
using KNE.UI.Adapter;
using KNE.Player.UI;
using Kne.GraphicsPrototype.Adapter;
using Lidara.UI.Core;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe partial class SceneProbe
{
    private sealed class Marker : UiComponent<UiVisual>
    {
        protected override UiVisual Describe() => Parameters;
    }

    internal static int Ui(string[] args)
    {
        if (args is not ["ui", "vk" or "gl" or "auto" or "reserve", var shaders, var reference])
            throw new ArgumentException("ui vk|gl|auto|reserve shaders reference");
        string mode = args[1];
        string folder = Directory.CreateDirectory(Path.Combine(shaders, mode)).FullName;
        using var video = new SdlVideo();
        var (assets, resources, theme) = LoadScene();
        // Project C uses the default animated backdrop. Even an opaque
        // background leaves its fractional boundary samples visible.
        theme = theme with { Backdrop = new(PatternKind.Waves, 0xFF704697, 24, 1) };
        string night = Path.Combine(reference, "night.png");
        using var loader = new ImageLoader(new());
        var source = new ImageSource(new(new("night", 1), 4, 3, default), night, new FileInfo(night).Length);
        using var lease = loader.LoadAsync(source, default).GetAwaiter().GetResult();
        assets.Add(source.Request.Key, lease.Value);
        var files = new[] { "lines", "strong" }.ToImmutableDictionary(name => "game/" + name + ".kneshader",
            name => File.ReadAllText(Path.Combine(reference, name + ".kneshader")));
        var samples = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(reference, "session.json")));
        using var typography = new SceneTypography(folder);
        var drawing = new UiDrawing(typography.Engine, theme.Font, "ru");
        using var overlay = new UiRoot(drawing, drawing);
        overlay.SetViewport(new(1280, 720));
        overlay.SetContent(UiElement.Create<Marker, UiVisual>("marker",
            new(new(Width: 48, Height: 48), Fill: 0xFFFF00FF)));
        overlay.TryPresent();
        resources = resources with
        {
            Images = resources.Images.Add("game/night.png", new("night", 4, 3)),
            Screens = resources.Screens.Add("marker", drawing.Translate("marker"))
        };
        var cache = new ProjectShaderCache();
        var log = new AllocationLog();
        var faults = new Queue<string>();
        var buffer = new CaptureBuffer();
        var stream = new SceneSession();
        var route = mode switch { "vk" => OutputMode.Vulkan, "gl" => OutputMode.OpenGL, _ => OutputMode.Auto };
        if (mode == "reserve") faults.Enqueue("Vulkan/borrow");
        using var host = new SurfaceHost(stream, route, (api, token) => new RecoveryWindow(api,
            new(token, faults, api, log, buffer, true), typography, shaders, assets, 1280, 720, controls: false));
        host.Open([]);
        RecoveryWindow Window() => (RecoveryWindow)host.Active!;
        var expected = mode is "gl" or "reserve" ? OutputMode.OpenGL : OutputMode.Vulkan;
        CheckProbe(Window().Api == expected && faults.Count == 0, "selection");
        using var ui = new LidaraDialogue(() => host.Dialogue);
        long sequence = 0;
        int checkedFrames = 0;
        using var captures = File.Open(Path.Combine(folder, "frames.bgra"), FileMode.CreateNew);
        using var vulkan = mode == "vk" ? null : File.OpenRead(Path.Combine(shaders, "vk", "frames.bgra"));
        foreach (int width in new[] { 1280, 960 })
        {
            int height = width * 9 / 16;
            var baseline = new Dictionary<string, byte[]>();
            // Feed the same immutable recording to the original composer and
            // Lidara on the same target. Readback is diagnostic only.
            foreach (bool adapted in new[] { false, true })
            {
                long generation = host.BeginPlayback(typography.Engine, dialogue: adapted ? ui : null);
                var initialTheme = theme;
                foreach (int version in new[] { 1, 2, 3, 6, 7, 8, 9 })
                {
                    Pump();
                    // The initial line has no rollback history yet. The
                    // recorded choice follows two completed lines.
                    theme = version == 3 ? initialTheme with
                    {
                        Footer = initialTheme.Footer.SetItem(0, initialTheme.Footer[0] with { Enabled = true })
                    } : initialTheme;
                    if (version == 8) generation = host.BeginPlayback(typography.Engine, dialogue: adapted ? ui : null);
                    var shot = RecordedScene.Snapshot(samples, version);
                    if (version == 7)
                        shot = shot with { Visuals = shot.Visuals with { OverlayScreen = "marker", ScreenLayer = "overlay" } };
                    var bound = cache.Prepare(resources, shot.Visuals, files).Resources;
                    var update = stream.ConfirmAsync(generation, version, new("ru", width, height),
                        _ => Task.FromResult(shot)).GetAwaiter().GetResult()!.Value;
                    int start = (version >= 8 ? version - 8 : version - 1) * 250;
                    foreach (int offset in version == 9 ? new[] { 0, 75, 150 } : new[] { 0 })
                    {
                        host.Elapsed = TimeSpan.FromMilliseconds(start + offset);
                        if (Projection.Physical(Window().View.Width, Window().View.DpiX) != width)
                            CheckProbe(host.Resize(++sequence, Window().Resize(width, height), theme, bound), "resize");
                        else CheckProbe(host.Paint(theme, bound), "paint");
                        string key = $"{width}-{version}-{offset}";
                        var bytes = Window().Pixels!.ToArray();
                        if (version is 1 or 3)
                            ProjectReference(Window(), Path.Combine(reference, "..", width.ToString()), folder, version, width, adapted);
                        if (!adapted) { baseline.Add(key, bytes); continue; }
                        WritePng(folder, key, bytes, width, height);
                        if (version == 3)
                            CompareUi(folder, "previous-" + key, baseline[key], bytes, width, height, width);
                        else RequirePixels(baseline[key], bytes);
                        captures.Write(bytes);
                        if (vulkan != null)
                        {
                            var other = new byte[bytes.Length];
                            vulkan.ReadExactly(other);
                            RequirePixels(other, bytes);
                        }
                        checkedFrames++;
                        var commands = Window().Last!.Commands.ToArray();
                        if (version == 9)
                        {
                            bool mixing = offset < 150;
                            CheckProbe(mixing == (Window().Last!.Transition != null) &&
                                (mixing ? host.Dialogue == null : Window().Frozen == 0), "transition");
                            continue;
                        }
                        CheckProbe(commands.Count(c => c.Layer == "dialogue" &&
                            c.Paint is Rectangle { Radius: 16.5 }) == 1, "duplicate or missing dialogue");
                        if (version == 7)
                        {
                            int filter = Array.FindLastIndex(commands, c => c.Paint is ApplyProgram);
                            CheckProbe(filter > Array.FindLastIndex(commands, c => c.Layer == "dialogue") &&
                                filter < Array.FindIndex(commands, c => c.Layer == "overlay:marker") &&
                                bytes.AsSpan((12 * width + 12) * 4, 4).SequenceEqual(new byte[] { 255, 0, 255, 255 }),
                                "filter boundary");
                        }
                        if (version != 3) continue;

                        var old = host.Dialogue!.Value;
                        var answer = ui.Frame!.Value.Nodes.Single(n => n.Key == "answer-2");
                        Rect r = old.Projection.Pixels(UiDrawing.RectOf(answer.Bounds));
                        double x = r.X + r.Width / 2, y = r.Y + r.Height / 2;
                        CheckProbe(ui.Press(old, x, y), "press");
                        if (width == 1280)
                        {
                            faults.Enqueue(Window().Api + "/borrow");
                            host.Draft = "draft";
                            CheckProbe(host.Paint(theme, bound) && faults.Count == 0 && host.Draft == "draft", "repair");
                        }
                        else
                        {
                            CheckProbe(!host.Resize(++sequence, default, theme, bound) && host.Dialogue == null, "suspend");
                            CheckProbe(host.Resize(++sequence, Window().View, theme, bound), "resume");
                        }
                        var current = host.Dialogue!.Value;
                        RequirePixels(bytes, Window().Pixels!);
                        CheckProbe(ReferenceEquals(stream.Current, update.State) && ui.Focused == answer.Id &&
                            ui.Release(current, x, y) == null && !ui.Press(old, x, y), "stale interaction");
                        CheckProbe(ui.Press(current, x, y) && ui.Release(current, x, y) is { Option: 2 } &&
                            ui.Release(current, x, y) == null && !ui.Press(current, x, y), "single intent");
                    }
                }
            }
        }
        // Replay the timed choice from the UI baseline at the physical
        // client sizes of the ordinary and minimum WPF windows.
        using var timed = new LidaraDialogue(() => host.Dialogue, focusFirst: false);
        foreach (int size in new[] { 1280, 640 })
        {
            var path = Path.Combine(reference, "..", "..", "..", "phase-7", "references", size.ToString(), "events.jsonl");
            var entry = File.ReadLines(path).Select(line => JsonSerializer.Deserialize<JsonElement>(line))
                .Single(e => e.GetProperty("action").GetString() == "choice");
            var pixels = entry.GetProperty("pixels");
            int w = pixels[0].GetInt32(), h = pixels[1].GetInt32();
            var version = host.BeginPlayback(typography.Engine, dialogue: timed);
            var shot = RecordedScene.Snapshot(samples, 3) with
            {
                Story = new("choice", "", "Куда пойти?", ["", "К реке", "В лес"])
                {
                    ChoicePlacement = ChoicePlacement.AboveCenter, ChoiceTimer = new(10, 10, "numeric"),
                    ChoiceOptions = [new("", true), new("К реке", false), new("В лес", true)]
                }
            };
            var accepted = stream.ConfirmAsync(version, 1, new("ru", w, h), _ => Task.FromResult(shot)).GetAwaiter().GetResult();
            CheckProbe(accepted != null && host.Resize(++sequence, Window().Resize(w, h), theme, resources), "timer resize");
            var bytes = Window().Pixels!;
            WritePng(folder, "timer-" + size, bytes, w, h);
            captures.Write(bytes);
            if (vulkan != null)
            {
                var other = new byte[bytes.Length];
                vulkan.ReadExactly(other);
                RequirePixels(other, bytes);
            }
            var frame = host.Dialogue!.Value;
            var options = timed.Frame!.Value.Nodes.Where(n => n.Semantics.Action == "choose").ToArray();
            CheckProbe(options.Length == 3 && Window().Last!.Commands.Last().Layer == "choice-timer", "timer");
            var disabled = frame.Projection.Pixels(UiDrawing.RectOf(options[1].Visible));
            var enabled = frame.Projection.Pixels(UiDrawing.RectOf(options[2].Visible));
            double x = enabled.X + enabled.Width / 2, y = enabled.Y + enabled.Height / 2;
            CheckProbe(!timed.Press(frame, x, disabled.Y + disabled.Height / 2) && timed.Press(frame, x, y), "timer hits");
            host.Elapsed = TimeSpan.FromSeconds(2);
            CheckProbe(host.Paint(theme, resources) && timed.Release(host.Dialogue!.Value, x, y) is { Option: 3 },
                "tick while pressed");
            checkedFrames++;
        }
        host.Dispose();
        CheckProbe(log.Balanced && faults.Count == 0 && host.Dialogue == null && vulkan?.ReadByte() is null or -1, "teardown");
        Console.WriteLine($"ui {mode} api={expected} frames={checkedFrames} intents=4 restored balanced");
        return 0;
    }
    // The WPF PNG includes window borders as letterboxing. Render once
    // with its exact recorded projection, then restore the interactive frame.
    private static void ProjectReference(RecoveryWindow window, string reference, string folder, int version, int width, bool adapted)
    {
        var entry = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(reference, "scene.json")))
            .GetProperty("frames")[version - 1];
        var stage = entry.GetProperty("stageInClient").Deserialize<double[]>()!;
        var projection = new Projection(stage[0], stage[1], (stage[2] - stage[0]) / 1280, (stage[3] - stage[1]) / 720);
        var frame = window.Last!;
        window.Present(frame with { Projection = projection });
        using var png = SKBitmap.Decode(Path.Combine(reference, entry.GetProperty("file").GetString()!));
        using var bitmap = png.Copy(SKColorType.Bgra8888);
        var key = (adapted ? "wpf" : "old-wpf") + $"-{width}-{version}";
        CompareUi(folder, key, bitmap.Bytes, window.Pixels!, png.Width, png.Height, width);
        WritePng(folder, key, window.Pixels!, width, width * 9 / 16);
        window.Present(frame);
    }

    private static void CompareUi(string folder, string key, byte[] reference, byte[] current, int width, int height, int stride)
    {
        int maximum = 0, above = 0, first = -1;
        CheckProbe(reference.Length == width * height * 4 && stride >= width && current.Length >= stride * height * 4,
            "Reference dimensions");
        var diff = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int pixel = y * width + x;
            int delta = 0;
            for (int channel = 0; channel < 4; channel++)
                delta = Math.Max(delta, Math.Abs(reference[pixel * 4 + channel] - current[(y * stride + x) * 4 + channel]));
            maximum = Math.Max(maximum, delta);
            if (delta > 1)
            {
                if (first < 0) first = pixel;
                above++;
            }
            diff[pixel * 4 + 2] = (byte)delta;
            diff[pixel * 4 + 3] = 255;
        }
        WritePng(folder, key + "-diff", diff, width, height);
        int x0 = first < 0 ? -1 : first % width, y0 = first < 0 ? -1 : first / width;
        File.AppendAllText(Path.Combine(folder, "diff.csv"), $"{key},{width * height},{maximum},{above},{x0},{y0}\n");
    }
}
