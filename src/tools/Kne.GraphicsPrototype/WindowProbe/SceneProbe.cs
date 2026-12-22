// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using KNE;
using Kne.GraphicsPrototype.Adapter;
using Graphics.Abstractions;
using KNE.Rendering;
using SDL;
using SkiaSharp;
using static SDL.SDL3;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe partial class SceneProbe
{
    private static string Fixture(string file) => Path.Combine(AppContext.BaseDirectory, "C", file);
    private static JsonElement Json(string file) => JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Fixture(file)));

    internal static int Run(string[] args)
    {
        bool motion = args[0] is "motion-gl" or "motion-vk";
        bool paired = motion && args[^1] == "--paired";
        if (paired)
        {
            args = args[..^1];
            if (args[1] == "verify") throw new ArgumentException("Fixed references use 1280x720");
        }
        if (motion)
        {
            if (args is not (["motion-gl", "verify" or "bare", _] or ["motion-gl", "run" or "first", _, _]
                or ["motion-vk", "verify" or "bare", _, _] or ["motion-vk", "run" or "first", _, _, _]))
                throw new ArgumentException("motion-gl|motion-vk verify|first|run|bare [shaders] output [Observe.exe]");
            args[0] = "scene-" + args[0][7..];
        }
        bool text = !motion && args[0] is "text-vk" or "text-gl";
        if (text) args[0] = "scene-" + args[0][5..];
        bool gl = args[0] == "scene-gl";
        if (!motion && args is not (["scene-vk", "verify" or "sdr", _, _, _] or ["scene-vk", "measure", _, _]
            or ["scene-gl", "verify", _, _] or ["scene-gl", "measure" or "missing-fence", _]))
            throw new ArgumentException("scene-vk verify|sdr|measure shader-directory output [Observe.exe] or scene-gl verify|measure|missing-fence output [Observe.exe]");
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        int output = gl ? 2 : 3;
        string folder = Path.GetFullPath(args[output]);
        if (Directory.Exists(folder)) throw new IOException("Use a new directory");
        Directory.CreateDirectory(folder);
        SDL_SetMainReady();
        Program.Require(SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO), "video");
        SDL_Window* window = null;
        try
        {
            if (paired) SampleHost(folder, "before");
            if (gl) ConfigureGl();
            // The comparison uses the same logical canvas as the exported
            // WPF player. Keep historical probes at their original pixel size.
            float scale = paired ? SDL_GetDisplayContentScale(SDL_GetPrimaryDisplay()) : 1;
            int width = (int)Math.Round(1280 * scale), height = (int)Math.Round(720 * scale);
            window = SDL_CreateWindow(gl ? "KNE OpenGL / C" : "KNE Vulkan / C", width, height,
                gl ? SDL_WindowFlags.SDL_WINDOW_OPENGL : SDL_WindowFlags.SDL_WINDOW_VULKAN);
            Program.Require(window != null, "window");
            Execute(window, text || motion, motion, args[1], gl ? null : args[2], folder, args.ElementAtOrDefault(output + 1), scale, paired);
            if (gl)
            {
                using var process = Process.GetCurrentProcess();
                Console.WriteLine($"GL only, vulkan-1.dll loaded={process.Modules.Cast<ProcessModule>().Any(m => string.Equals(m.ModuleName, "vulkan-1.dll", StringComparison.OrdinalIgnoreCase))}");
            }
            return 0;
        }
        catch (NotSupportedException ex) { Console.Error.WriteLine(ex.Message); return 2; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally
        {
            if (window != null) SDL_DestroyWindow(window);
            SDL_Quit();
            if (paired) SampleHost(folder, "closed");
        }
    }

    private static void SampleHost(string folder, string stage)
    {
        using var host = Process.GetCurrentProcess();
        long? Usage(string kind) => GpuMemory.Read(kind).TryGetValue(host.Id, out var value) ? value : null;
        File.WriteAllText(Path.Combine(folder, stage + ".json"), JsonSerializer.Serialize(new
        {
            at = Now(), ws = host.WorkingSet64, priv = host.PrivateMemorySize64,
            allocated = GC.GetTotalAllocatedBytes(), cpuMs = host.TotalProcessorTime.TotalMilliseconds,
            dedicated = Usage("Dedicated"), sharedBytes = Usage("Shared")
        }));
    }

    private static (Dictionary<Asset, Pixels>, SceneResources, SceneTheme) LoadScene()
    {
        var assets = new Dictionary<Asset, Pixels>();
        var images = SceneResources.Empty.Images.ToBuilder();
        foreach (var id in new[] { "bg", "actor" })
        {
            using var png = SKBitmap.Decode(Fixture(id + ".png"));
            using var rgba = png.Copy(SKColorType.Rgba8888);
            if (rgba.AlphaType == SKAlphaType.Unpremul) throw new InvalidDataException("Expected premultiplied RGBA");
            images.Add("game/" + id + ".png", new(id, rgba.Width, rgba.Height));
            assets.Add(new(id, 1), new((uint)rgba.Width, (uint)rgba.Height, rgba.Bytes));
        }
        var resources = SceneResources.Empty with { Revision = 1, Images = images.ToImmutable() };
        var json = Json("theme.json");
        var panel = json.GetProperty("dialogue");
        var theme = new SceneTheme(json.GetProperty("character_width").GetInt32(), panel.GetProperty("height").GetInt32(),
            panel.GetProperty("margin").GetInt32(), FontSize: panel.GetProperty("font_size").GetInt32())
        {
            Footer = [new("Назад", 32.646667, false), new("История", 46.546667, true),
                new("Авто", 26.05, true), new("Сохранить", 57.996667, true),
                new("Загрузить", 53.333333, false), new("Меню", 33.736667, true)]
        };
        return (assets, resources, theme);
    }

    internal static void ConfigureGl()
    {
        Program.Require(SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_MAJOR_VERSION, 3) &&
            SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_MINOR_VERSION, 3) &&
            SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_PROFILE_MASK, (int)SDL_GLProfile.SDL_GL_CONTEXT_PROFILE_CORE) &&
            SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_DOUBLEBUFFER, 1), "GL profile");
    }

    private static void Execute(SDL_Window* window, bool text, bool motion, string mode, string? shaders, string folder, string? observer, float rasterScale, bool paired)
    {
        bool verify = motion ? mode == "verify" : mode != "measure";
        var timing = motion ? new GpuSamples() : null;
        float white = SDL_GetFloatProperty(SDL_GetWindowProperties(window), SDL_PROP_WINDOW_SDR_WHITE_LEVEL_FLOAT, 1);
        int pixelWidth, pixelHeight;
        Program.Require(SDL_GetWindowSizeInPixels(window, &pixelWidth, &pixelHeight), "client size");
        int width = pixelWidth, height = pixelHeight;
        if (width != Math.Round(1280 * rasterScale) || height != Math.Round(720 * rasterScale))
            throw new InvalidOperationException("Unexpected drawable extent");
        if (timing != null) timing.RasterHeight = height;
        var display = SDL_GetCurrentDisplayMode(SDL_GetDisplayForWindow(window));
        Program.Require(display != null, "current display");
        float hz = display->refresh_rate;
        Console.WriteLine($"desktop={display->w}x{display->h} refresh={hz} runtime={Environment.Version} SDL={SDL_GetVersion()}");
        Console.WriteLine($"mode={mode} validation={verify && shaders != null} displayWhite={white}");
        if (!motion) Console.WriteLine($"client={width}x{height} scale={SDL_GetWindowDisplayScale(window)} scene=C publication=1 time=0 warmup=30");

        var (assets, resources, theme) = LoadScene();
        int labels = 0;
        void ObserveText(Draw draw, Projection projection) => labels++;
        using var typography = text ? new SceneTypography(Fixture("scene.json"), folder) : null;
        using var layer = typography == null ? null : new SkiaLayer(typography, ObserveText);
        long deviceStart = Now();
        using ISceneOutput gpu = shaders == null
            ? new GlOutput(window, width, height) { Timing = timing, TextCommand = ObserveText, Layer = layer }
            : new VulkanOutput(window, (uint)width, (uint)height, true, verify, verify, mode == "sdr" || (motion && verify) ? 1 : white) { Timing = timing, TextCommand = ObserveText, Layer = layer };
        long deviceEnd = Now();
        if (gpu is GlOutput gl)
        {
            gl.Initialize(assets, verify, mode == "missing-fence");
            if (verify && !motion) SwitchWindows(gl);
        }
        else if (gpu is VulkanOutput vk)
        {
            if (vk.Size.Width != width || vk.Size.Height != height) throw new InvalidOperationException("swapchain size");
            if (motion && File.ReadAllText(Path.Combine(shaders!, "Scene.frag")) != ControlShaders.Source())
                throw new InvalidDataException("Stale shader source. Rebuild the SPIR-V files.");
            vk.Initialize(assets, File.ReadAllBytes(Path.Combine(shaders!, "vert.spv")),
                File.ReadAllBytes(Path.Combine(shaders!, "frag.spv")), verify);
        }
        if (motion)
        {
            if (paired)
                Console.WriteLine($"drawable={width}x{height} deviceUs={(deviceEnd-deviceStart)/10} setupUs={(Now()-deviceEnd)/10}");
            Play(window, gpu, theme, resources, folder, mode, observer, white, hz, assets, rasterScale, paired);
            return;
        }
        var snapshot = RecordedScene.Snapshot(Json("session.json"), 1);
        var session = new SceneSession();
        session.ConfirmAsync(session.BeginSession(), 1, new("ru", 1280, 720), _ => Task.FromResult(snapshot)).GetAwaiter().GetResult();
        using var surface = new SceneSurface(session, gpu);
        // C is static. Fix animation time so all renderers receive identical frames.
        void DrawScene()
        {
            Pump();
            var frame = surface.Prepare(new(1280, 720, 1, 1), TimeSpan.Zero, theme, resources)!;
            if (frame.Id.Frame == 1)
            {
                // Preserve concrete paint types, including deferred text. A
                // rendering comparison must reject different inputs first.
                var commands = frame.Commands.Select(d => new { d.Bounds, d.Clip, Kind = d.Paint.GetType().Name, Paint = (object)d.Paint });
                File.WriteAllBytes(Path.Combine(folder, "input.json"), JsonSerializer.SerializeToUtf8Bytes(new
                {
                    width, height, scale = SDL_GetWindowDisplayScale(window), white, hz, frame.Id, frame.Projection, frame.Time,
                    commands, assets = assets.Select(pair => new { pair.Key, pair.Value.Width, pair.Value.Height, pair.Value.Rgba })
                }));
            }
            int before = labels;
            if (!surface.TryPresent(frame) || labels - before != 8) throw new InvalidOperationException("scene publication");
        }

        if (verify)
        {
            gpu.Capture = data => Save(folder, "dialogue", data);
            DrawScene();
            gpu.Capture = null;
        }
        for (int i = 0; i < 30; i++) DrawScene();
        var times = new double[verify ? 60 : 300];
        var samples = new (long Wait, long Acquire, long Submit, long Present)[times.Length];
        for (int i = 0; i < times.Length; ++i)
        {
            long start = Stopwatch.GetTimestamp();
            DrawScene();
            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            samples[i] = gpu.LastTicks;
        }
        double Ms(long ticks) => ticks * 1000d / Stopwatch.Frequency;
        File.WriteAllLines(Path.Combine(folder, "present-ms.csv"), samples.Select((s, i) =>
            $"{times[i]:F4},{Ms(s.Wait):F4},{Ms(s.Acquire):F4},{Ms(s.Submit):F4},{Ms(s.Present):F4}")
            .Prepend("total,fence,acquire,recordSubmit,present"));
        Array.Sort(times);
        Console.WriteLine($"calls={times.Length} textCommands={labels} skia={text} p50={times[times.Length/2-1]:F3} p95={times[(int)(.95*times.Length)-1]:F3} ms");
        if (!verify) return;

        // An asymmetric frame tests the drawing target without any KNE layout.
        Rect full = new(0, 0, 1280, 720);
        var controls = new DrawingFrame(default, new(0, 0, 1, 1), default, FramePlan.Compose([
            new(full, full, new Rectangle(0xFF0040FF)),
            new(new(0, 0, 48, 48), new(12, 12, 24, 24), new Rectangle(0xFFFF0000)),
            new(new(1232, 0, 48, 48), full, new Rectangle(0xFF00FF00)),
            new(new(0, 672, 48, 48), full, new Rectangle(0xFFFFFFFF)),
            new(new(1232, 672, 48, 48), full, new Rectangle(0xFF000000)),
            new(new(0, 696, 1280, 24), full, new Rectangle(0x80FF0000))
        ], ResourceTable.Empty)) { Width = 1280, Height = 720 };
        gpu.Capture = data => Save(folder, "controls", data);
        gpu.Present(controls);
        gpu.Capture = null;
        if (text)
        {
            // Exercise a fresh native frame after Skia, then resume the same
            // publication. Both slots must reproduce the original pixels.
            var original = surface.Prepare(new(1280, 720, 1, 1), TimeSpan.Zero, theme, resources)!;
            VerifyTextFrames(gpu, folder, original);
            VerifySensitivity(gpu, original);
            if (gpu is GlOutput current) SwitchWindows(current);
            gpu.Capture = data => Save(folder, "resumed", data);
            DrawScene();
            gpu.Capture = data => Save(folder, "other-slot", data);
            DrawScene();
            gpu.Capture = null;
        }
        Ramp(window, folder, observer!, green =>
        {
            var commands = controls.Commands.SetItem(0, new(full, full, new Rectangle(0xFF0000FFu | (uint)green << 8)));
            gpu.Present(controls.WithCommands(commands));
        });
    }

    private static void VerifySensitivity(ISceneOutput gpu, DrawingFrame frame)
    {
        // Vary one command at a time on the same backend. These deliberately
        // incorrect frames never replace the reference or enter timing runs.
        byte[] reference = [];
        gpu.Capture = pixels => reference = pixels;
        gpu.Present(frame);
        if (reference.Length != 1280 * 720 * 4) throw new InvalidDataException("Control capture");

        void Reject(string name, DrawingFrame variant)
        {
            int above = 0, maximum = 0;
            gpu.Capture = pixels =>
            {
                for (int i = 0; i < reference.Length; i += 4)
                {
                    int delta = SceneComparison.Delta(reference, pixels, i);
                    if (delta > 1) above++;
                    maximum = Math.Max(maximum, delta);
                }
            };
            gpu.Present(variant);
            if (above == 0) throw new InvalidDataException($"Missed defect {name}");
            Console.WriteLine($"rejected={name} above1={above} max={maximum}");
        }

        var commands = frame.Commands;
        var actor = commands.Single(c => c.Paint is Image { Texture.Id: "actor" });
        var dialogue = commands.Single(c => c.Paint is Text { Value: "Первый\nВторой" });
        var reversed = ((Text)dialogue.Paint) with { Value = "Второй\nПервый" };
        Reject("missing-actor", frame.WithCommands(commands.Remove(actor)));
        Reject("shift-2px", frame.WithCommands(commands.Replace(actor,
            actor with { Bounds = actor.Bounds with { X = actor.Bounds.X + 2 } })));
        Reject("reversed-lines", frame.WithCommands(commands.Replace(dialogue, dialogue with { Paint = reversed })));
        gpu.Capture = null;
    }

    private static void VerifyTextFrames(ISceneOutput gpu, string folder, DrawingFrame frame)
    {
        var stage = Json("scene.json").GetProperty("frames")[0].GetProperty("stageInClient");
        double left = stage[0].GetDouble(), top = stage[1].GetDouble();
        var projection = new Projection(left, top, (stage[2].GetDouble() - left) / 1280,
            (stage[3].GetDouble() - top) / 720);
        gpu.Capture = data => Save(folder, "projected", data);
        gpu.Present(frame with { Projection = projection });

        // Pure drawing commands. No session, project assets or WPF objects
        // are needed to lay out the mixed-script and clipping sample.
        var sample = TypographySample.Create();
        gpu.Capture = data => Save(folder, "typography", data);
        gpu.Present(sample);
        gpu.Capture = null;
    }

    private static void SwitchWindows(GlOutput primary)
    {
        bool rejected = Task.Run(() =>
        {
            try { primary.Show(false); return false; }
            catch (InvalidOperationException ex) when (ex.Message == "GL owner thread") { return true; }
        }).GetAwaiter().GetResult();
        if (!rejected) throw new InvalidOperationException("GL accepted foreign thread");
        Console.WriteLine("GL foreign thread rejected");
        var other = SDL_CreateWindow("KNE GL context", 320, 180, SDL_WindowFlags.SDL_WINDOW_OPENGL);
        Program.Require(other != null, "second window");
        try
        {
            using var secondary = new GlOutput(other, 320, 180);
            secondary.Show(true);
            primary.Show(false);
            secondary.Show(false);
        }
        finally { SDL_DestroyWindow(other); }
        primary.Show(false);
        Console.WriteLine("GL switch=second,primary,second,close,primary");
    }

    // The 5.3 OpenGL control only clears the window. It does not interpret the scene.
    internal static int GlReference(string[] args)
    {
        if (args is not [_, _, _]) throw new ArgumentException("ramp-gl directory Observe.exe");
        SDL_SetMainReady();
        Program.Require(SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO), "video");
        SDL_Window* window = null;
        try
        {
            Program.Require(SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_MAJOR_VERSION, 3) &&
                SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_MINOR_VERSION, 3) &&
                SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_PROFILE_MASK, (int)SDL_GLProfile.SDL_GL_CONTEXT_PROFILE_CORE),
                "GL profile");
            window = SDL_CreateWindow("KNE 5.3 GL reference", 1280, 720, SDL_WindowFlags.SDL_WINDOW_OPENGL);
            Program.Require(window != null, "GL window");
            using var gl = new GlOutput(window, 1280, 720);
            Ramp(window, args[1], args[2], value => gl.Clear(false, value / 255f));
            return 0;
        }
        finally
        {
            if (window != null) SDL_DestroyWindow(window);
            SDL_Quit();
        }
    }

    private static void Ramp(SDL_Window* window, string folder, string observer, Action<byte> show)
    {
        nint hwnd = SDL_GetPointerProperty(SDL_GetWindowProperties(window), SDL_PROP_WINDOW_WIN32_HWND_POINTER, 0);
        foreach (string format in new[] { "rgb", "linear" })
        {
            var output = Path.Combine(folder, format);
            Directory.CreateDirectory(output);
            show(0);
            using var process = Process.Start(new ProcessStartInfo(observer)
            {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                ArgumentList = { hwnd.ToString(), Environment.ProcessId.ToString(), output, "--" + format }
            })!;
            try
            {
                var clock = Stopwatch.StartNew();
                while (!File.Exists(Path.Combine(output, "observer.ready")))
                {
                    if (process.HasExited || clock.ElapsedMilliseconds > 7000) throw new IOException("WGC startup");
                    Pump();
                    Thread.Sleep(10);
                }
                foreach (byte value in new byte[] { 0, 32, 64, 96, 128, 159, 191, 223, 255 })
                {
                    clock.Restart();
                    do { Pump(); show(value); Thread.Sleep(12); } while (clock.ElapsedMilliseconds < 150);
                }
            }
            finally
            {
                File.WriteAllText(Path.Combine(output, "observer.stop"), "");
                if (!process.WaitForExit(5000)) { process.Kill(); throw new TimeoutException("WGC stop"); }
            }
            if (process.ExitCode != 0) throw new IOException($"WGC {process.ExitCode}");
        }
    }

    private static void Pump()
    {
        SDL_Event e;
        while (SDL_PollEvent(&e))
            if (e.Type is SDL_EventType.SDL_EVENT_QUIT or SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED)
                throw new OperationCanceledException("Window closed");
    }

    private static void Save(string folder, string name, byte[] bgra)
    {
        void Check(int x, int y, int rgb)
        {
            int offset = (y * 1280 + x) * 4;
            for (int i = 0; i < 3; i++)
                if (Math.Abs(bgra[offset + i] - (rgb >> (8 * i) & 255)) > 1)
                    throw new InvalidDataException($"{name} pixel {x},{y} expected {rgb:X6}");
            if (bgra[offset + 3] != 255) throw new InvalidDataException("opaque output");
        }
        if (name == "controls")
        {
            Check(11, 12, 0x0040ff);
            Check(12, 12, 0xff0000);
            Check(35, 35, 0xff0000);
            Check(36, 35, 0x0040ff);
            Check(1279, 0, 0x00ff00);
            Check(0, 695, 0xffffff);
            Check(1279, 695, 0);
            Check(0, 696, 0xff7f7f);
            Check(1279, 696, 0x800000);
            Check(640, 719, 0x80207f);
        }
        else if (name is "dialogue" or "resumed")
        {
            // C has a 4x4 gradient, a transparent orange actor starting
            // at y=400 and a panel of color ED21162F covering both layers.
            Check(0, 0, 0x182864);
            Check(1279, 0, 0x722864);
            Check(1120, 399, 0x723b64);
            Check(1120, 400, 0xffa500);
            Check(1040, 460, 0xb57331);
            Check(640, 480, 0x8e60b5);
            Check(640, 550, 0x241933);
            Check(1110, 550, 0x31202c);
            Check(460, 658, 0x322046);
            Check(640, 699, 0x8e60b5);
            Check(640, 700, 0x455264);
        }
        if (name is "resumed" or "other-slot")
        {
            // Comparing the APIs alone could miss the same absent text on
            // both. Require ink inside each recorded line, away from borders.
            foreach (var (top, bottom) in new[] { (505, 531), (542, 579), (579, 617) })
            {
                int ink = 0;
                for (int y = top; y < bottom; y++)
                    for (int x = 185; x < 320; x++)
                        if (bgra[(y * 1280 + x) * 4 + 2] > 150) ink++;
                if (ink < 100) throw new InvalidDataException($"Missing text at {top}");
            }
        }
        int width = 1280, height = 720;
        if (name.StartsWith("projected", StringComparison.Ordinal))
        {
            // Same client bounds as the WPF PNG, no resampling. Only the
            // diagnostic copy removes the unused right and bottom margins.
            var frame = Json("scene.json").GetProperty("frames")[0];
            width = frame.GetProperty("PixelWidth").GetInt32();
            height = frame.GetProperty("PixelHeight").GetInt32();
            if (width > 1280 || height > 720) throw new InvalidDataException("WPF extent");
            for (int y = 0; y < height; y++)
                Array.Copy(bgra, y * 1280 * 4, bgra, y * width * 4, width * 4);
        }
        else if (name == "typography")
        {
            Check(740, 410, 0x181228);
            Check(765, 368, 0xffc465);
        }
        Console.WriteLine($"{name} samples=ok");
        WritePng(folder, name, bgra, width, height);
    }

    private static void WritePng(string folder, string name, byte[] bgra, int width, int height)
    {
        using var image = SKImage.FromPixelCopy(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul), bgra);
        using var stream = File.Create(Path.Combine(folder, name + ".png"));
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        encoded.SaveTo(stream);
    }
}
