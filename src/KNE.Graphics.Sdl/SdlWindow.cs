// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using SDL;
using static SDL.SDL3;
using static SDL.SDL_GLAttr;
using static SDL.SDL_EventType;

namespace KNE.Graphics.Sdl;

public sealed class SdlFailure(string message) : InvalidOperationException(message);

public readonly record struct DisplayArea(double Left, double Top, double Width, double Height);

internal unsafe sealed class SdlVideo : IDisposable
{
    internal static void Require(bool ok, string step)
    {
        if (!ok) throw new SdlFailure($"{step}: {SDL_GetError()}");
    }

    // SDL video and its event queue belong to one thread even when several
    // displays coexist. Only the last owner may tear down the native subsystem.
    private static readonly Lock gate = new();
    private static int thread, owners;
    private bool released;

    internal SdlVideo()
    {
        lock (gate)
        {
            if (owners == 0)
            {
                SDL_SetMainReady();
                // The editor can already have an SDL2 window for a WPF shader.
                // Keep SDL3's Win32 window procedure on a separate class.
                if (OperatingSystem.IsWindows())
                {
                    const uint byteAlignClient = 0x1000, ownDc = 0x0020;
                    Require(SDL_RegisterApp("KNE_SDL3", byteAlignClient | ownDc, 0), "window class");
                }
                try { Require(SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO), "video"); }
                catch
                {
                    if (OperatingSystem.IsWindows()) SDL_UnregisterApp();
                    throw;
                }
                thread = Environment.CurrentManagedThreadId;
            }
            CheckThread();
            owners++;
        }
    }

    internal static void CheckThread()
    {
        if (thread != Environment.CurrentManagedThreadId) throw new InvalidOperationException("SDL video thread");
    }

    internal static float PrimaryScale => SDL_GetDisplayContentScale(SDL_GetPrimaryDisplay());
    internal static int Displays
    {
        get
        {
            int count;
            var ids = SDL_GetDisplays(&count);
            SDL_free(ids);
            return count;
        }
    }

    // The host runs a single event loop on the video thread, including
    // while no frame is due. Only expose/restore invalidate a static frame.
    private static bool Dispatch(SDL_Event e)
    {
        if (e.Type is SDL_EVENT_QUIT or SDL_EVENT_WINDOW_CLOSE_REQUESTED)
            throw new OperationCanceledException("Window closed");
        return e.Type is SDL_EVENT_WINDOW_EXPOSED or SDL_EVENT_WINDOW_RESTORED;
    }

    internal static bool? Wait(int ms)
    {
        SDL_Event e;
        return SDL_WaitEventTimeout(&e, ms) ? Dispatch(e) : null;
    }

    internal static void Pump(Action<SDL_MouseWheelEvent>? wheel = null)
    {
        SDL_Event e;
        while (SDL_PollEvent(&e))
        {
            Dispatch(e);
            if (e.Type == SDL_EVENT_MOUSE_WHEEL) wheel?.Invoke(e.wheel);
        }
    }

    internal static void Delay(long ticks) => SDL_DelayPrecise(checked((ulong)ticks * 100));
    public void Dispose()
    {
        lock (gate)
        {
            if (released) return;
            CheckThread();
            released = true;
            if (--owners != 0) return;
            SDL_Quit();
            if (OperatingSystem.IsWindows()) SDL_UnregisterApp();
            thread = 0;
        }
    }
}

internal unsafe sealed class SdlWindow : IExplicitWindow, IContextWindow, IDisposable
{
    private SDL_Window* handle;
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly bool borrowed;

    // Legacy window probes retain ownership of their native window.
    internal SdlWindow(SDL_Window* window) { handle = window; borrowed = true; }

    internal SdlWindow(string name, bool vulkan, int width, int height, bool resizable = false, int samples = 0, bool hidden = false)
    {
        if (!vulkan)
        {
            SdlVideo.Require(SDL_GL_SetAttribute(SDL_GL_CONTEXT_MAJOR_VERSION, 3) &&
                SDL_GL_SetAttribute(SDL_GL_CONTEXT_MINOR_VERSION, 3) &&
                SDL_GL_SetAttribute(SDL_GL_CONTEXT_PROFILE_MASK, (int)SDL_GLProfile.SDL_GL_CONTEXT_PROFILE_CORE) &&
                SDL_GL_SetAttribute(SDL_GL_DOUBLEBUFFER, 1) &&
                SDL_GL_SetAttribute(SDL_GL_MULTISAMPLEBUFFERS, samples > 0 ? 1 : 0) &&
                SDL_GL_SetAttribute(SDL_GL_MULTISAMPLESAMPLES, samples), "GL profile");
        }
        var flags = vulkan ? SDL_WindowFlags.SDL_WINDOW_VULKAN : SDL_WindowFlags.SDL_WINDOW_OPENGL;
        if (resizable) flags |= SDL_WindowFlags.SDL_WINDOW_RESIZABLE | SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY;
        if (hidden) flags |= SDL_WindowFlags.SDL_WINDOW_HIDDEN;
        handle = SDL_CreateWindow(name, width, height, flags);
        SdlVideo.Require(handle != null, "window");
    }

    private SDL_Window* Handle
    {
        get
        {
            if (owner != Environment.CurrentManagedThreadId) throw new InvalidOperationException("Window owner thread");
            ObjectDisposedException.ThrowIf(handle == null, this);
            return handle;
        }
    }

    internal WindowEvents? Events { get; set; }
    internal SDL_WindowID Id => SDL_GetWindowID(Handle);
    internal void Center(DisplayArea area, int width, int height)
    {
        // The editor sends its monitor work area in DIP. Locate that display
        // before selecting a scale, since the hidden window can start elsewhere.
        int count;
        var displays = SDL_GetDisplays(&count);
        double scale = Scale;
        try
        {
            double best = double.MaxValue;
            for (int i = 0; i < count; i++)
            {
                SDL_Rect work;
                double dpi = SDL_GetDisplayContentScale(displays[i]);
                if (dpi <= 0 || !SDL_GetDisplayUsableBounds(displays[i], &work)) continue;
                double distance = Math.Abs(work.x / dpi - area.Left) + Math.Abs(work.y / dpi - area.Top);
                if (distance >= best) continue;
                best = distance;
                scale = dpi;
            }
        }
        finally { SDL_free(displays); }

        int top = 0, left = 0, bottom = 0, right = 0;
        SDL_GetWindowBordersSize(Handle, &top, &left, &bottom, &right);
        double fit = Math.Min(scale, Math.Min((area.Width * scale - left - right) / width,
            (area.Height * scale - top - bottom) / height));
        if (fit <= 0) return;
        int w = Math.Max(1, (int)Math.Round(width * fit)), h = Math.Max(1, (int)Math.Round(height * fit));
        int x = (int)Math.Round((area.Left + area.Width / 2) * scale - (w + right - left) / 2d);
        int y = (int)Math.Round((area.Top + area.Height / 2) * scale - (h + bottom - top) / 2d);
        SdlVideo.Require(SDL_SetWindowPosition(Handle, x, y), "position");
        Resize(w, h);
    }
    internal void Hide() => SdlVideo.Require(SDL_HideWindow(Handle), "hide");
    internal void Reveal()
    {
        SdlVideo.Require(SDL_ShowWindow(Handle), "show");
        // A non-activating playtest must not take keyboard focus back
        // immediately after SDL_ShowWindow respected the caller's hint.
        if (SDL_GetHintBoolean("SDL_WINDOW_ACTIVATE_WHEN_SHOWN", true)) SDL_RaiseWindow(Handle);
    }
    internal void Fullscreen(bool enabled) =>
        SdlVideo.Require(SDL_SetWindowFullscreen(Handle, enabled), "fullscreen");

    internal void InputArea(int x, int y, int width, int height)
    {
        SDL_Rect rect = new() { x = x, y = y, w = Math.Max(1, width), h = Math.Max(1, height) };
        SdlVideo.Require(SDL_SetTextInputArea(Handle, &rect, 0), "IME input area");
    }

    internal DisplayArea WorkArea()
    {
        SDL_Rect bounds;
        SdlVideo.Require(SDL_GetDisplayUsableBounds(SDL_GetDisplayForWindow(Handle), &bounds), "display work area");
        double s = Scale;
        return new(bounds.x / s, bounds.y / s, bounds.w / s, bounds.h / s);
    }

    internal (int Width, int Height) AvailableClientSize()
    {
        SDL_Rect bounds;
        SdlVideo.Require(SDL_GetDisplayUsableBounds(SDL_GetDisplayForWindow(Handle), &bounds), "display work area");
        int top = 0, left = 0, bottom = 0, right = 0;
        SDL_GetWindowBordersSize(Handle, &top, &left, &bottom, &right);
        return (Math.Max(1, bounds.w - left - right), Math.Max(1, bounds.h - top - bottom));
    }

    internal void Sync() => SdlVideo.Require(SDL_SyncWindow(Handle), "sync window");

    internal void TextInput(bool enabled) =>
        SdlVideo.Require(enabled ? SDL_StartTextInput(Handle) : SDL_StopTextInput(Handle), "text input");
    internal nint Hwnd => SDL_GetPointerProperty(SDL_GetWindowProperties(Handle), SDL_PROP_WINDOW_WIN32_HWND_POINTER, 0);
    internal float White => SDL_GetFloatProperty(SDL_GetWindowProperties(Handle), SDL_PROP_WINDOW_SDR_WHITE_LEVEL_FLOAT, 1);
    internal float Scale => SDL_GetWindowDisplayScale(Handle);
    internal static Action<string>? Trace { get; set; }
    internal float Refresh()
    {
        var display = SDL_GetCurrentDisplayMode(SDL_GetDisplayForWindow(Handle));
        SdlVideo.Require(display != null, "current display");
        Trace?.Invoke($"desktop={display->w}x{display->h} refresh={display->refresh_rate} runtime={Environment.Version} SDL={SDL_GetVersion()}");
        return display->refresh_rate;
    }

    // SDL window coordinates are client pixels on the DPI-aware Windows
    // host. Sample after a move so ScreenPosition follows the window.
    internal (int X, int Y) ScreenOrigin()
    {
        int x, y;
        SdlVideo.Require(SDL_GetWindowPosition(Handle,&x,&y),"window position");
        return (x,y);
    }

    internal (int Width, int Height) Pixels()
    {
        int w, h;
        SdlVideo.Require(SDL_GetWindowSizeInPixels(Handle, &w, &h), "pixels");
        return (SDL_GetWindowFlags(Handle) & SDL_WindowFlags.SDL_WINDOW_MINIMIZED) != 0 ? default : (w, h);
    }

    internal void SetModalParent(SdlWindow parent)
    {
        SdlVideo.Require(SDL_SetWindowParent(Handle,parent.Handle),"modal parent");
        SdlVideo.Require(SDL_SetWindowModal(Handle,true),"modal window");
    }

    internal void FixedSize() =>
        SdlVideo.Require(SDL_SetWindowResizable(Handle,false), "fixed dialog size");

    internal void MinimumSize(int width, int height) =>
        SdlVideo.Require(SDL_SetWindowMinimumSize(Handle, width, height), "minimum size");

    internal void Resize(int width, int height)
    {
        bool ok = width == 0 ? SDL_MinimizeWindow(Handle) : SDL_SetWindowSize(Handle, width, height);
        SdlVideo.Require(ok && SDL_SyncWindow(Handle), "change window");
        SDL_PumpEvents();
    }

    internal void Restore()
    {
        SdlVideo.Require(SDL_RestoreWindow(Handle) && SDL_SyncWindow(Handle), "restore");
        SDL_PumpEvents();
    }

    public nint Extensions(out uint count)
    {
        uint n;
        var names = SDL_Vulkan_GetInstanceExtensions(&n);
        SdlVideo.Require(names != null && n > 0, "WSI extensions");
        count = n;
        return (nint)names;
    }

    public ulong CreateSurface(nint instance)
    {
        VkSurfaceKHR_T* result;
        SdlVideo.Require(SDL_Vulkan_CreateSurface(Handle, (VkInstance_T*)instance, null, &result), "SDL surface");
        return (ulong)result;
    }

    public void DestroySurface(nint instance, ulong surface) =>
        SDL_Vulkan_DestroySurface((VkInstance_T*)instance, (VkSurfaceKHR_T*)surface, null);

    public nint CreateContext()
    {
        var value = SDL_GL_CreateContext(Handle);
        SdlVideo.Require(value != null, "GL context");
        return (nint)value;
    }

    public void DestroyContext(nint context) =>
        SdlVideo.Require(SDL_GL_DestroyContext((SDL_GLContextState*)context), "delete GL");

    public bool Bind(nint context)
    {
        bool Current() => SDL_GL_GetCurrentContext() == (SDL_GLContextState*)context && SDL_GL_GetCurrentWindow() == Handle;
        return Current() || (SDL_GL_MakeCurrent(Handle, (SDL_GLContextState*)context) && Current());
    }

    public nint Resolve(string name) => SDL_GL_GetProcAddress(name);
    public void Swap()
    {
        if (!SDL_GL_SwapWindow(Handle)) throw new OutputFault("swap", SDL_GetError() ?? "GL window unavailable");
    }

    public int SetInterval(int interval)
    {
        int actual;
        SdlVideo.Require(SDL_GL_SetSwapInterval(interval), "GL swap interval");
        SdlVideo.Require(SDL_GL_GetSwapInterval(&actual), "GL swap interval readback");
        return actual;
    }

    public (int, int, int, int, int, bool) Format()
    {
        static int Value(SDL_GLAttr key)
        {
            int value;
            SdlVideo.Require(SDL_GL_GetAttribute(key, &value), key.ToString());
            return value;
        }

        return (Value(SDL_GL_RED_SIZE), Value(SDL_GL_GREEN_SIZE), Value(SDL_GL_BLUE_SIZE), Value(SDL_GL_ALPHA_SIZE),
            Value(SDL_GL_MULTISAMPLEBUFFERS) == 0 ? 0 : Value(SDL_GL_MULTISAMPLESAMPLES), Value(SDL_GL_DOUBLEBUFFER) == 1);
    }

    public void Dispose()
    {
        Events?.Dispose();
        if (handle != null && !borrowed) SDL_DestroyWindow(Handle);
        handle = null;
    }
}
