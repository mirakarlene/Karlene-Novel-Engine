// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using SDL;
using static SDL.SDL3;
using static SDL.SDL_EventType;

namespace KNE.Graphics.Sdl;

public enum WindowAction { Close, Resize, Repaint, Blur, Focus, Key, Text, Move, Press, Release, Wheel, Composition, KeyUp, PointerLeave }
public enum WindowKey { Other, Enter, Space, Tab, Escape, Up, Down, Left, Right, Backspace, Delete, Home, End, PageUp, PageDown }
public readonly record struct WindowInput(WindowAction Action, WindowKey Key = default, bool Shift = false,
    bool Repeat = false, double X = 0, double Y = 0, int Steps = 0, string? Text = null)
{
    public bool MiddleButton { get; init; }
    public bool RightButton { get; init; }
    // Missing button-up (e.g. another window took capture). Only editor
    // motion reports button state. Synthetic input may leave it unknown.
    public bool? LeftPressed { get; init; }
    public bool Control { get; init; }
    public bool Alt { get; init; }
    public bool DoubleClick { get; init; }
    public bool Win { get; init; }
    public int ScanCode { get; init; }
    public char Shortcut { get; init; }
}

// The native watch can run on any thread. It only schedules the current
// poller. Routes and mailboxes are accessed exclusively on the video thread.
public sealed unsafe class WindowEvents : IDisposable
{
    private static readonly Dictionary<SDL_WindowID, WindowEvents> routes = [];
    private static volatile WindowEvents? poller;
    private readonly SdlWindow window;
    private readonly SDL_WindowID id;
    private readonly Action wake;
    private readonly ulong since;
    private readonly Queue<(WindowInput Value, ulong Time)> pending = new(64);
    private bool closed;
    public static ulong NowNs => SDL_GetTicksNS();
    // Per-window opt-in. Runtime clients still receive only left clicks
    // and their original key set even when an editor window is polling.
    public bool EditorInput { get; set; }

    // SDL commits and preedit must reach the same editor. Keep optional
    // events out of legacy clients that only consume committed text.
    public bool TriggerInput { get; set; }
    public bool PlayerInput { get; set; }

    internal WindowEvents(SdlWindow window, Action wake)
    {
        SdlVideo.CheckThread();
        id = window.Id;
        this.window = window;
        this.wake = wake;
        since = NowNs;
        routes.Add(id, this);
        if (poller == null)
        {
            if (!SDL_AddEventWatch(&Wake, 0))
            {
                routes.Remove(id);
                throw new SdlFailure("SDL event watch");
            }
            poller = this;
        }
        window.Events = this;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static SDLBool Wake(nint context, SDL_Event* e)
    {
        // SDL inserts an internal sentinel while polling. Waking on it would
        // schedule a fresh dispatcher operation every time the queue emptied.
        if (e->Type != SDL_EVENT_POLL_SENTINEL)
        {
            try { poller?.wake(); }
            catch (Exception error) { System.Diagnostics.Trace.TraceError(error.ToString()); }
        }
        return true;
    }

    public bool Drain(Action<WindowInput> receive) => DrainTimed((input, _) => receive(input));

    // Keep timing separate from WindowInput equality. A consumer may defer
    // delivery until the native queue has been drained.
    public bool DrainTimed(Action<WindowInput, ulong> receive)
    {
        SdlVideo.CheckThread();
        ObjectDisposedException.ThrowIf(closed, this);
        bool more = this == poller && Poll();
        for (int i = 0; !closed && i < 64 && pending.TryDequeue(out var item); i++)
            receive(item.Value, item.Time);
        return !closed && (more || pending.Count != 0);
    }

    private bool Poll()
    {
        // Translate before polling again. The native UTF-8 string can expire
        // before another dispatcher operation gets to consume this batch.
        for (int i = 0; i < 64; i++)
        {
            SDL_Event e;
            if (!SDL_PollEvent(&e)) return false;
            if (e.Type == SDL_EVENT_QUIT)
            {
                foreach (var route in routes.Values)
                    route.Enqueue(new(WindowAction.Close), e.common.timestamp);
            }
            else if (routes.TryGetValue(e.window.windowID, out var target) && target.Translate(e) is { } input)
                target.Enqueue(input, e.common.timestamp);
        }
        return true;
    }

    private void Enqueue(WindowInput input, ulong time)
    {
        // Re-observing the same HWND creates a fresh input generation. Reject
        // messages left in SDL as well as retiring the previous mailbox.
        if (time != 0 && time < since) return;
        pending.Enqueue((input, time));
        if (this != poller && pending.Count == 1) wake();
    }

    private WindowInput? Translate(SDL_Event e)
    {
        if ((PlayerInput || EditorInput) && e.Type == SDL_EVENT_TEXT_EDITING)
            return new(WindowAction.Composition, Text: Marshal.PtrToStringUTF8((nint)e.edit.text));
        if (EditorInput || PlayerInput)
        {
            if (EditorInput && e.Type==SDL_EVENT_MOUSE_MOTION)
                return new WindowInput(WindowAction.Move,X:e.motion.x,Y:e.motion.y)
                    { LeftPressed=((uint)e.motion.state & 1)!=0 };
            // The player needs key-up for simultaneous keys and holds only
            // while a scene subscribes to events.
            if (TriggerInput && e.Type == SDL_EVENT_WINDOW_MOUSE_LEAVE) return new(WindowAction.PointerLeave);
            if ((EditorInput || TriggerInput) && e.Type==SDL_EVENT_KEY_UP)
                return new WindowInput(WindowAction.KeyUp,Key(e.key.scancode)) { ScanCode=(int)e.key.scancode };
            if (e.Type==SDL_EVENT_KEY_DOWN)
            {
                var code=e.key.scancode;
                bool control=(e.key.mod & SDL_Keymod.SDL_KMOD_CTRL)!=0;
                var key=Key(code);
                return new WindowInput(WindowAction.Key,key,(e.key.mod & SDL_Keymod.SDL_KMOD_SHIFT)!=0,e.key.repeat)
                {
                    ScanCode=(int)code,
                    Win=(e.key.mod & SDL_Keymod.SDL_KMOD_GUI)!=0,
                    Control=control,
                    Alt=(e.key.mod & SDL_Keymod.SDL_KMOD_ALT)!=0,
                    Shortcut=control && code is >=SDL_Scancode.SDL_SCANCODE_A and <=SDL_Scancode.SDL_SCANCODE_Z
                        ? (char)('A'+(int)code-(int)SDL_Scancode.SDL_SCANCODE_A) : default
                };
            }
            if (e.Type is SDL_EVENT_MOUSE_BUTTON_DOWN or SDL_EVENT_MOUSE_BUTTON_UP &&
                (EditorInput && e.button.button is 1 or 3 || TriggerInput && e.button.button is 1 or 2 or 3))
            {
                var mods=SDL_GetModState();
                return new WindowInput(e.Type==SDL_EVENT_MOUSE_BUTTON_DOWN ? WindowAction.Press : WindowAction.Release,
                    Shift:(mods & SDL_Keymod.SDL_KMOD_SHIFT)!=0,X:e.button.x,Y:e.button.y)
                    { Control=(mods & SDL_Keymod.SDL_KMOD_CTRL)!=0,RightButton=e.button.button==3,
                        MiddleButton=e.button.button==2, DoubleClick=e.button.clicks==2 };
            }
            if (e.Type==SDL_EVENT_MOUSE_WHEEL)
                return new WindowInput(WindowAction.Wheel,X:e.wheel.mouse_x,Y:e.wheel.mouse_y,Steps:Math.Sign(e.wheel.y))
                    { Control=(SDL_GetModState() & SDL_Keymod.SDL_KMOD_CTRL)!=0 };
        }
        return TranslateCommon(e);
    }

    private static WindowInput? TranslateCommon(SDL_Event e) => e.Type switch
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
        SDL_Scancode.SDL_SCANCODE_PAGEDOWN => WindowKey.PageDown,
        _ => WindowKey.Other
    };

    public void Dispose()
    {
        if (closed) return;
        SdlVideo.CheckThread();
        closed = true;
        window.Events = null;
        pending.Clear();
        routes.Remove(id);
        if (poller != this) return;
        poller = routes.Values.FirstOrDefault();
        // An already scheduled drain on the retired owner can no longer poll.
        // Transfer responsibility even if no more native events arrive.
        if (poller != null) poller.wake();
        else SDL_RemoveEventWatch(&Wake, 0);
    }
}
