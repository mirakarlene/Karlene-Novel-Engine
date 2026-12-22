// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using KNE;
using Kne.GraphicsPrototype.Adapter;
using Kne.GraphicsPrototype.Drawing;
using SDL;
using SkiaSharp;
using static SDL.SDL3;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe class SceneProbe
{
    private static string Fixture(string file) => Path.Combine(AppContext.BaseDirectory, "C", file);
    private static JsonElement Json(string file) => JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Fixture(file)));

    internal static int Run(string[] args)
    {
        if (args is not ([_, "verify" or "sdr", _, _, _] or [_, "measure", _, _]))
            throw new ArgumentException("scene-vk verify|sdr|measure shader-directory output-directory [Observe.exe]");
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string folder = Path.GetFullPath(args[3]);
        if (Directory.Exists(folder)) throw new IOException("Use a new directory");
        Directory.CreateDirectory(folder);
        SDL_SetMainReady();
        Program.Require(SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO), "video");
        SDL_Window* window = null;
        try
        {
            window = SDL_CreateWindow("KNE 5.3 Vulkan / C", 1280, 720, SDL_WindowFlags.SDL_WINDOW_VULKAN);
            Program.Require(window != null, "window");
            Execute(window, args[1], args[2], folder, args.ElementAtOrDefault(4));
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally
        {
            if (window != null) SDL_DestroyWindow(window);
            SDL_Quit();
        }
    }

    private static void Execute(SDL_Window* window, string mode, string shaders, string folder, string? observer)
    {
        bool verify = mode != "measure";
        float white = SDL_GetFloatProperty(SDL_GetWindowProperties(window), SDL_PROP_WINDOW_SDR_WHITE_LEVEL_FLOAT, 1);
        Console.WriteLine($"mode={mode} validation={verify} displayWhite={white}");
        int labels = 0;
        using var gpu = new VulkanOutput(window, 1280, 720, true, verify, verify, mode == "sdr" ? 1 : white)
        {
            TextCommand = (_, _) => ++labels
        };
        if (gpu.Size.Width != 1280 || gpu.Size.Height != 720) throw new InvalidOperationException("Expected 1280x720 pixels");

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
        gpu.Initialize(assets, File.ReadAllBytes(Path.Combine(shaders, "vert.spv")),
            File.ReadAllBytes(Path.Combine(shaders, "frag.spv")), verify);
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
        var snapshot = Json("session.json")[0].GetProperty("snapshot").Deserialize<RuntimeSnapshot>()!;
        var session = new SceneSession();
        session.ConfirmAsync(session.BeginSession(), 1, new("ru", 1280, 720), _ => Task.FromResult(snapshot)).GetAwaiter().GetResult();
        using var surface = new SceneSurface(session, gpu);
        var watch = Stopwatch.StartNew();
        void DrawScene()
        {
            Pump();
            var frame = surface.Prepare(new(1280, 720, 1, 1), watch.Elapsed, theme, resources)!;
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
        Console.WriteLine($"calls={times.Length} deferredText={labels} p50={times[times.Length/2-1]:F3} p95={times[(int)(.95*times.Length)-1]:F3} ms");
        if (!verify) return;

        // An asymmetric frame tests the drawing target without any KNE layout.
        Rect full = new(0, 0, 1280, 720);
        var controls = new DrawingFrame(default, new(0, 0, 1, 1), default, [
            new(full, full, new Rectangle(0xFF0040FF)),
            new(new(0, 0, 48, 48), new(12, 12, 24, 24), new Rectangle(0xFFFF0000)),
            new(new(1232, 0, 48, 48), full, new Rectangle(0xFF00FF00)),
            new(new(0, 672, 48, 48), full, new Rectangle(0xFFFFFFFF)),
            new(new(1232, 672, 48, 48), full, new Rectangle(0xFF000000)),
            new(new(0, 696, 1280, 24), full, new Rectangle(0x80FF0000))
        ]);
        gpu.Capture = data => Save(folder, "controls", data);
        gpu.Present(controls);
        gpu.Capture = null;
        Ramp(window, folder, observer!, green =>
        {
            var commands = controls.Commands.SetItem(0, new(full, full, new Rectangle(0xFF0000FFu | (uint)green << 8)));
            gpu.Present(controls with { Commands = commands });
        });
    }

    // The OpenGL control only clears the window. It does not interpret the scene.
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
        else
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
        Console.WriteLine($"{name} samples=ok");
        using var image = SKImage.FromPixelCopy(new SKImageInfo(1280, 720, SKColorType.Bgra8888, SKAlphaType.Premul), bgra);
        using var stream = File.Create(Path.Combine(folder, name + ".png"));
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        encoded.SaveTo(stream);
    }
}
