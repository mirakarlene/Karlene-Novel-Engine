// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using SDL;
using static SDL.SDL3;
using static SDL.SDL_EventType;
using static SDL.SDL_GLAttr;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe class Program
{
    internal static void Require(bool ok, string step) => SdlVideo.Require(ok, step);

    internal static bool SampleColor { get; private set; }

    private static int Main(string[] args)
    {
        SdlWindow.Trace = OutputLog.Write = line => Console.WriteLine(line);
        if (args is ["editor", ..]) return SceneProbe.Editor(args);
        if (args is ["ui", ..]) return SceneProbe.Ui(args);
        if (args is ["track", ..]) return SceneProbe.Track(args);
        if (args is ["transitions", ..]) return SceneProbe.Transitions(args);
        if (args is ["graphs", ..]) return SceneProbe.Graphs(args);
        if (args is ["typecheck", ..]) return SceneProbe.TypeCheck(args);
        if (args is ["layers", ..]) return SceneProbe.Layers(args);
        if (args is ["resources", ..]) return SceneProbe.Resources(args);
        if (args is ["cost", ..]) return SceneProbe.Cost(args);
        if (args is ["devices", ..]) return DeviceProbe.Run(args);
        if (args is ["chain-memory", ..]) return SceneProbe.ChainMemory(args);
        if (args is ["compare-live",var liveRoot]) return SceneProbe.CompareLive(liveRoot);
        if (args is ["ui-session" or "live" or "budget" or "replay-budget", ..]) return SceneProbe.Live(args);
        if (args is ["sessions", ..]) return SceneProbe.Sessions(args);
        if (args is ["recover", ..]) return SceneProbe.Recovery(args);
        if (args is ["compare" or "compare-wpf" or "compare-sessions", ..])
        {
            // Reserve exit 1 for a measured pixel difference. Bad inputs
            // must not be reported as a successful WPF audit with warnings.
            try { return SceneComparison.Compare(args); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException)
            {
                Console.Error.WriteLine(ex.Message);
                return 2;
            }
        }
        if (args is ["ramp-gl", ..]) return SceneProbe.GlReference(args);
        if (args is ["emit-effects", var file])
        {
            File.WriteAllText(file, ControlShaders.Source());
            return 0;
        }
        if (args is ["motion-gl" or "motion-vk" or "scene-vk" or "scene-gl" or "text-gl" or "text-vk", ..]) return SceneProbe.Run(args);
        if (args is [_, _, _, "--sample"])
        {
            SampleColor = true;
            args = args[..3];
        }
        if (args is not [("silk-vk" or "silk-gl" or "veldrid-vk" or "veldrid-gl"), _, _] ||
            !OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            throw new ArgumentException("Expected win-x64, mode, path to Observe.exe and a new output directory.");
        string mode = args[0], observer = Path.GetFullPath(args[1]), root = Path.GetFullPath(args[2]);
        if (Directory.Exists(root) || !File.Exists(observer)) throw new ArgumentException("Check output and observer");
        Directory.CreateDirectory(root);
        SDL_SetMainReady();
        Require(SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO), "video");
        try
        {
            ClientMetrics.CheckScaleChange();
            Console.WriteLine("scale-model=1.5->2 density=1,2");
            int displays;
            var ids = SDL_GetDisplays(&displays);
            SDL_free(ids);
            Console.WriteLine($"mode={mode} SDL={SDL_GetVersion()} displays={displays} owner={Environment.CurrentManagedThreadId}");
            Require(SDL_GL_SetAttribute(SDL_GL_CONTEXT_MAJOR_VERSION, 3) &&
                SDL_GL_SetAttribute(SDL_GL_CONTEXT_MINOR_VERSION, 3) &&
                SDL_GL_SetAttribute(SDL_GL_CONTEXT_PROFILE_MASK, (int)SDL_GLProfile.SDL_GL_CONTEXT_PROFILE_CORE) &&
                SDL_GL_SetAttribute(SDL_GL_STENCIL_SIZE, 8), "GL attributes");

            // No renderer is active while the window test changes the extent.
            // Swapchain recreation during rendering belongs to the next probes.
            using (var a = new Window(mode, 1))
            {
                a.Events();
                a.Open(mode);
                a.Verify(observer, Path.Combine(root, "first"));
                using (var b = new Window(mode, 2))
                {
                    b.Open(mode);
                    b.Verify(observer, Path.Combine(root, "second"));
                }
                a.Verify(observer, Path.Combine(root, "survivor"));
                a.Output.TestSkia();
            }
            Console.WriteLine("released=2");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally { SDL_Quit(); }
    }
}

internal unsafe sealed class Window : IDisposable
{
    private readonly SDL_Window* window;
    private readonly SDL_WindowID id;
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly nint hwnd;
    private readonly HashSet<SDL_EventType> seen = [];
    private bool mouse;
    private IOutput? output;

    internal IOutput Output => output ?? throw new InvalidOperationException();

    internal Window(string mode, int number)
    {
        var flag = mode.EndsWith("-vk", StringComparison.Ordinal) ? SDL_WindowFlags.SDL_WINDOW_VULKAN : SDL_WindowFlags.SDL_WINDOW_OPENGL;
        window = SDL_CreateWindow($"KNE 5.2 {mode} / {number}", 640, 360, flag | SDL_WindowFlags.SDL_WINDOW_RESIZABLE | SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY);
        Program.Require(window != null, "window");
        id = SDL_GetWindowID(window);
        hwnd = SDL_GetPointerProperty(SDL_GetWindowProperties(window), SDL_PROP_WINDOW_WIN32_HWND_POINTER, 0);
        if (hwnd == 0) { SDL_DestroyWindow(window); throw new InvalidOperationException("HWND"); }
    }

    private ClientMetrics Metrics()
    {
        int w, h, px = 0, py = 0;
        Program.Require(SDL_GetWindowSize(window, &w, &h) && SDL_GetWindowSizeInPixels(window, &px, &py), "size");
        float scale = SDL_GetWindowDisplayScale(window);
        Program.Require(w > 0 && h > 0 && px > 0 && py > 0 && scale > 0, "extent");
        return new(w, h, px, py, scale);
    }

    private (int W, int H) Size()
    {
        var m = Metrics();
        Console.WriteLine(FormattableString.Invariant($"client={m.Width}x{m.Height} pixels={m.PixelsX}x{m.PixelsY} scale={m.Scale} dip={m.DipWidth:F2}x{m.DipHeight:F2}"));
        return (m.PixelsX, m.PixelsY);
    }

    // SDL events belong to the main thread. A queued mouse sample avoids
    // moving the user's cursor. It is an injection, not hardware input.
    internal void Events()
    {
        Size();
        Pump(80);
        seen.Clear();
        Program.Require(SDL_SetWindowSize(window, 768, 432) && SDL_SyncWindow(window), "resize");
        Pump(100);
        Program.Require(seen.Contains(SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED) && Size() == (768, 432), "pixel resize");
        SDL_Event e = default;
        e.motion = new() { type = SDL_EVENT_MOUSE_MOTION, windowID = id, x = 192, y = 108 };
        Program.Require(SDL_PushEvent(&e), "mouse");
        Pump(80);
        Program.Require(mouse, "mouse routing");
        seen.Clear();
        Program.Require(SDL_MinimizeWindow(window) && SDL_SyncWindow(window), "minimize");
        Pump(150);
        Program.Require(seen.Contains(SDL_EVENT_WINDOW_MINIMIZED) && SDL_GetWindowFlags(window).HasFlag(SDL_WindowFlags.SDL_WINDOW_MINIMIZED), "minimized");
        Program.Require(SDL_RestoreWindow(window) && SDL_SyncWindow(window), "restore");
        Pump(150);
        Program.Require(seen.Contains(SDL_EVENT_WINDOW_RESTORED) && !SDL_GetWindowFlags(window).HasFlag(SDL_WindowFlags.SDL_WINDOW_MINIMIZED), "restored");
        Console.WriteLine("resize=ok minimize=ok restore=ok mouse=queued");
    }

    internal void Open(string mode)
    {
        var (w, h) = Size();
        output = mode switch
        {
            "silk-vk" => new VulkanOutput(new SdlWindow(window), new(w, h, Scene: false, SampleColor: Program.SampleColor)),
            "silk-gl" => new GlOutput(new SdlWindow(window), new(w, h, Scene: false, SampleColor: Program.SampleColor)),
            _ => new VeldridOutput(window, hwnd, mode == "veldrid-vk", (uint)w, (uint)h)
        };
    }

    private void Pump(int milliseconds)
    {
        if (Environment.CurrentManagedThreadId != owner) throw new InvalidOperationException("event thread");
        var watch = Stopwatch.StartNew();
        SDL_Event e;
        while (watch.ElapsedMilliseconds < milliseconds)
        {
            if (!SDL_WaitEventTimeout(&e, 10)) continue;
            if (e.Type == SDL_EVENT_QUIT || e.Type == SDL_EVENT_WINDOW_CLOSE_REQUESTED)
                throw new OperationCanceledException("Window closed");
            if (e.Type == SDL_EVENT_MOUSE_MOTION && e.motion.windowID == id && e.motion.x == 192 && e.motion.y == 108)
            {
                var m = Metrics();
                var point = m.ToDip(e.motion.x, e.motion.y);
                mouse = Math.Abs(point.X - m.DipWidth / 4) < .001 && Math.Abs(point.Y - m.DipHeight / 4) < .001;
            }
            if (e.window.windowID != id) continue;
            if (e.Type == SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED) Size();
            seen.Add(e.Type);
        }
    }

    internal void Verify(string observer, string dir)
    {
        Directory.CreateDirectory(dir);
        Output.Show(false);
        Pump(150);
        using var process = Process.Start(new ProcessStartInfo(observer)
        {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            ArgumentList = { hwnd.ToString(), Environment.ProcessId.ToString(), dir, "--rgb" }
        })!;
        try
        {
            var watch = Stopwatch.StartNew();
            while (!File.Exists(Path.Combine(dir, "observer.ready")))
            {
                if (process.HasExited || watch.ElapsedMilliseconds > 7000) throw new IOException("WGC startup");
                Pump(20);
            }
            // Repeat blue after capture begins so a static compositor cannot
            // omit the first sample. Verify both transitions externally.
            foreach (bool red in new[] { false, true, false })
            {
                Output.Show(red);
                Pump(250);
            }
        }
        finally
        {
            File.WriteAllText(Path.Combine(dir, "observer.stop"), "");
            if (!process.WaitForExit(5000)) { process.Kill(); throw new TimeoutException("WGC stop"); }
        }
        if (process.ExitCode != 0) throw new IOException($"WGC {process.ExitCode}");
        int[] values = File.ReadLines(Path.Combine(dir, "display.csv")).Skip(1).Select(line => int.Parse(line.Split(',')[2])).ToArray();
        int high = Array.FindIndex(values, v => v > 200);
        if (high < 1 || !values.Take(high).Any(v => v < 50) || !values.Skip(high).Any(v => v < 50))
            throw new InvalidDataException("Missing visible blue/red/blue sequence: " + string.Join(',', values.Take(20)));
        Console.WriteLine($"wgc={Path.GetFileName(dir)} samples={values.Length} red={values.Min()}..{values.Max()} transitions=2");
    }

    public void Dispose()
    {
        try { output?.Dispose(); }
        finally { SDL_DestroyWindow(window); }
    }
}
