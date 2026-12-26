// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using SDL;
using static SDL.SDL3;
using static SDL.SDL_EventType;

namespace KNE.Graphics.Sdl;

public enum WindowAction { Close, Resize, Repaint, Blur, Focus, Key, Text, Move, Press, Release, Wheel }
public enum WindowKey { Other, Enter, Space, Tab, Escape, Up, Down, Left, Right, Backspace, Delete, Home, End, PageUp }
public readonly record struct WindowInput(WindowAction Action, WindowKey Key = default, bool Shift = false,
    bool Repeat = false, double X = 0, double Y = 0, int Steps = 0, string? Text = null);

// One video queue for the single-window playtest. The STA dispatcher delivers
// native messages. The watch can run on any thread and only schedules a drain.
public sealed unsafe class WindowEvents : IDisposable
{
    private readonly SDL_WindowID id;
    private GCHandle signal;
    public static ulong NowNs => SDL_GetTicksNS();

    internal WindowEvents(SdlWindow window, Action wake)
    {
        id = window.Id;
        signal = GCHandle.Alloc(wake);
        if (SDL_AddEventWatch(&Wake, GCHandle.ToIntPtr(signal))) return;
        signal.Free();
        throw new SdlFailure("SDL event watch");
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static SDLBool Wake(nint context, SDL_Event* e)
    {
        // SDL inserts an internal sentinel while polling. Waking on it would
        // schedule a fresh dispatcher operation every time the queue emptied.
        if (e->Type != SDL_EVENT_POLL_SENTINEL)
        {
            try { ((Action)GCHandle.FromIntPtr(context).Target!)(); }
            catch (Exception error) { System.Diagnostics.Trace.TraceError(error.ToString()); }
        }
        return true;
    }

    public bool Drain(Action<WindowInput> receive) => DrainTimed((input, _) => receive(input));

    // Keep timing separate from WindowInput equality. A consumer may defer
    // delivery until the native queue has been drained.
    public bool DrainTimed(Action<WindowInput, ulong> receive)
    {
        ObjectDisposedException.ThrowIf(!signal.IsAllocated, this);
        // Bound native work even when resize or mouse motion floods the queue.
        for (int i = 0; i < 64; i++)
        {
            SDL_Event e;
            if (!SDL_PollEvent(&e)) return false;
            if (e.Type == SDL_EVENT_QUIT) receive(new(WindowAction.Close), e.common.timestamp);
            else if (e.window.windowID == id && Translate(e) is { } input)
                receive(input, e.common.timestamp);
            if (!signal.IsAllocated) return false;
        }
        return true;
    }

    private static WindowInput? Translate(SDL_Event e) => e.Type switch
    {
        SDL_EVENT_WINDOW_CLOSE_REQUESTED => new(WindowAction.Close),
        SDL_EVENT_WINDOW_RESTORED or SDL_EVENT_WINDOW_RESIZED or SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED or
            SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED or SDL_EVENT_WINDOW_DISPLAY_CHANGED or
            SDL_EVENT_WINDOW_MINIMIZED => new(WindowAction.Resize),
        SDL_EVENT_WINDOW_EXPOSED => new(WindowAction.Repaint),
        SDL_EVENT_WINDOW_FOCUS_LOST => new(WindowAction.Blur),
        SDL_EVENT_WINDOW_FOCUS_GAINED => new(WindowAction.Focus),
        SDL_EVENT_KEY_DOWN => new(WindowAction.Key, Key(e.key.scancode),
            (e.key.mod & SDL_Keymod.SDL_KMOD_SHIFT) != 0, e.key.repeat),
        SDL_EVENT_TEXT_INPUT => new(WindowAction.Text, Text: Marshal.PtrToStringUTF8((nint)e.text.text)),
        SDL_EVENT_MOUSE_MOTION => new(WindowAction.Move, X: e.motion.x, Y: e.motion.y),
        SDL_EVENT_MOUSE_BUTTON_DOWN or SDL_EVENT_MOUSE_BUTTON_UP when e.button.button == 1 =>
            new(e.Type == SDL_EVENT_MOUSE_BUTTON_DOWN ? WindowAction.Press : WindowAction.Release,
                X: e.button.x, Y: e.button.y),
        SDL_EVENT_MOUSE_WHEEL => new(WindowAction.Wheel, X: e.wheel.mouse_x, Y: e.wheel.mouse_y, Steps: Math.Sign(e.wheel.y)),
        _ => null
    };

    private static WindowKey Key(SDL_Scancode code) => code switch
    {
        SDL_Scancode.SDL_SCANCODE_RETURN or SDL_Scancode.SDL_SCANCODE_KP_ENTER => WindowKey.Enter,
        SDL_Scancode.SDL_SCANCODE_SPACE => WindowKey.Space,
        SDL_Scancode.SDL_SCANCODE_TAB => WindowKey.Tab,
        SDL_Scancode.SDL_SCANCODE_ESCAPE => WindowKey.Escape,
        SDL_Scancode.SDL_SCANCODE_UP => WindowKey.Up,
        SDL_Scancode.SDL_SCANCODE_DOWN => WindowKey.Down,
        SDL_Scancode.SDL_SCANCODE_LEFT => WindowKey.Left,
        SDL_Scancode.SDL_SCANCODE_RIGHT => WindowKey.Right,
        SDL_Scancode.SDL_SCANCODE_BACKSPACE => WindowKey.Backspace,
        SDL_Scancode.SDL_SCANCODE_DELETE => WindowKey.Delete,
        SDL_Scancode.SDL_SCANCODE_HOME => WindowKey.Home,
        SDL_Scancode.SDL_SCANCODE_END => WindowKey.End,
        SDL_Scancode.SDL_SCANCODE_PAGEUP => WindowKey.PageUp,
        _ => WindowKey.Other
    };

    public void Dispose()
    {
        if (!signal.IsAllocated) return;
        SDL_RemoveEventWatch(&Wake, GCHandle.ToIntPtr(signal));
        signal.Free();
    }
}
