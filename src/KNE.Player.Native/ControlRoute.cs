// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using KNE.Graphics.Output;
using SDL;
using static SDL.SDL3;
using static SDL.SDL_EventType;

namespace KNE.Player.Native;

// Only used by explicit verification runs. Drive the real SDL event queue,
// never the global keyboard. Assert each result before issuing the next key.
internal static unsafe class ControlRoute
{
    // Repeat the same route at half the pixel extent. Resize before accepting
    // input so a stale key cannot be attributed to the newly scaled frame.
    internal static void CheckSize(SceneWindow window, long version, (int Width, int Height) minimum)
    {
        var view = version == 4 ? window.Resize(minimum.Width, minimum.Height) : window.Metrics();
        int width = (int)Math.Round(view.Width * view.DpiX);
        int height = (int)Math.Round(view.Height * view.DpiY);
        if (width < minimum.Width || height < minimum.Height || (version >= 4 && (width, height) != minimum))
            throw new InvalidDataException($"Unexpected A-min viewport {width}x{height}");
        if (version is 1 or 4) Console.WriteLine($"viewport {width}x{height} scale={view.DpiX}");
    }

    internal static void Permission(int questions, string? action, string mode)
    {
        if (action != "no" || questions > 2) throw new InvalidDataException("Incorrect permission state");
        Console.WriteLine($"permission {questions} focused-no");
        if (mode == "--verify-prompt-close") { Close(); return; }
        if (questions == 2 || mode == "--verify-services") Push(SDL_EVENT_KEY_DOWN, SDL_Scancode.SDL_SCANCODE_TAB);
        Enter();
    }

    // Repeat after denial and again after approval. Re-read the consent
    // file on every request to catch accidentally caching a decision in RAM.
    internal static void Full(long version, RuntimeSnapshot snapshot, int questions, int reads, string profile)
    {
        var story = snapshot.Story;
        int turn = (int)((version - 1) % 7);
        int run = (int)((version - 1) / 7);
        Console.WriteLine($"turn {version} {story.Kind}");
        switch (turn)
        {
            case 0 when version == 1 && story.Kind == "idle":
                Push(SDL_EVENT_KEY_DOWN, SDL_Scancode.SDL_SCANCODE_F11);
                Push(SDL_EVENT_KEY_DOWN, SDL_Scancode.SDL_SCANCODE_RETURN, SDL_Keymod.SDL_KMOD_ALT);
                Push(SDL_EVENT_KEY_DOWN, SDL_Scancode.SDL_SCANCODE_TAB);
                Push(SDL_EVENT_KEY_DOWN, SDL_Scancode.SDL_SCANCODE_TAB, SDL_Keymod.SDL_KMOD_SHIFT);
                Enter();
                break;
            case 1 when story.Text.Contains("first|second") && story.TextEffect?.Kind == "wave":
            case 2 when story.Options.Length == 5:
                Enter();
                break;
            case 3 when story.ChoiceTimer is { Seconds: 2 } && story.ChoicePlacement == ChoicePlacement.AboveCenter:
                if (run != 0) Enter(); // The first pass must expire without a key.
                break;
            case 4 when story.Text == "Имя" && story.Input is { AutoFocus: true, Prompt: "Имя" }:
                Push(SDL_EVENT_TEXT_EDITING);
                Push(SDL_EVENT_WINDOW_FOCUS_LOST);
                Push(SDL_EVENT_TEXT_INPUT); // stale commit while blurred must be discarded
                Push(SDL_EVENT_WINDOW_FOCUS_GAINED);
                Push(SDL_EVENT_TEXT_EDITING);
                Push(SDL_EVENT_KEY_DOWN, SDL_Scancode.SDL_SCANCODE_ESCAPE);
                Push(SDL_EVENT_TEXT_EDITING);
                Push(SDL_EVENT_TEXT_INPUT);
                Push(SDL_EVENT_KEY_DOWN, SDL_Scancode.SDL_SCANCODE_Z, SDL_Keymod.SDL_KMOD_CTRL);
                Push(SDL_EVENT_KEY_DOWN, SDL_Scancode.SDL_SCANCODE_Y, SDL_Keymod.SDL_KMOD_CTRL);
                Enter();
                break;
            case 5 when story.Text == (run == 0 ? "1:2:Мира" : "1:1:Мира") &&
                new PersistentGameStore(profile).Get("last").GetString() == "Мира":
                Enter();
                break;
            case 6 when story.Text == "Граф" && questions == Math.Min(run + 1, 2) && reads == run &&
                File.Exists(Path.Combine(profile, GameSystemConsent.FileName)) == (run > 0):
                Enter();
                break;
            case 0 when story.EndAction == "menu":
                if (run == 3) Close(); else Enter();
                break;
            default: throw new InvalidDataException($"Unexpected A-full state at {version}: {story.Kind}");
        }
    }

    internal static void Next(long version, RuntimeSnapshot snapshot)
    {
        var story = snapshot.Story;
        Console.WriteLine($"frame {version} {story.Kind} {story.Text} {string.Join('|', story.Options)}");
        switch (version)
        {
            case 1 when story.Kind == "idle":
            case 2 or 5 when story is { Kind: "dialogue", Text: "first|second" }:
                Enter();
                break;
            case 3 or 6 when story is { Kind: "choice", Text: "Выход", Options: ["Назад", "Дальше"] }:
                if (version == 3) Push(SDL_EVENT_KEY_DOWN, SDL_Scancode.SDL_SCANCODE_TAB);
                Enter();
                break;
            case 4 when story is { Kind: "completed", EndAction: "menu" } &&
                snapshot.Variables.GetProperty("route").GetInt32() == 2:
                Console.WriteLine("route 2 menu");
                Enter();
                break;
            case 7 when story is { Kind: "completed", EndAction: "menu" } &&
                snapshot.Variables.GetProperty("route").GetInt32() == 1:
                Console.WriteLine("route 1 menu");
                Close();
                break;
            default: throw new InvalidDataException("Unexpected A-min state");
        }
    }

    private static (int X, int Y, int Width, int Height)? floating;
    internal static void CheckWindow(bool expected)
    {
        int count, x, y, width, height;
        var windows = SDL_GetWindows(&count);
        try
        {
            if (count != 1 || ((SDL_GetWindowFlags(windows[0]) & SDL_WindowFlags.SDL_WINDOW_FULLSCREEN) != 0) != expected)
                throw new InvalidDataException("Wrong fullscreen mode");
            if (expected) return;
            if (!SDL_GetWindowPosition(windows[0], &x, &y) || !SDL_GetWindowSize(windows[0], &width, &height))
                throw new InvalidDataException("Cannot query window bounds");
            floating ??= (x, y, width, height);
            if (floating != (x, y, width, height)) throw new InvalidDataException("Window bounds changed");
            Console.WriteLine($"window {width}x{height}");
        }
        finally { SDL_free(windows); }
    }

    internal static void LoseFocus() => Push(SDL_EVENT_WINDOW_FOCUS_LOST);
    internal static void RestoreFocus() => Push(SDL_EVENT_WINDOW_FOCUS_GAINED);
    internal static void Enter() => Push(SDL_EVENT_KEY_DOWN, SDL_Scancode.SDL_SCANCODE_RETURN);
    internal static void Close() => Push(SDL_EVENT_WINDOW_CLOSE_REQUESTED);

    private static void Push(SDL_EventType type, SDL_Scancode key = default, SDL_Keymod modifiers = default)
    {
        int count;
        var windows = SDL_GetWindows(&count);
        try
        {
            if (count != 1) throw new InvalidOperationException("Expected one player window");
            SDL_Event e = default;
            e.window.windowID = SDL_GetWindowID(windows[0]);
            e.type = (uint)type;
            if (type == SDL_EVENT_KEY_DOWN) { e.key.scancode = key; e.key.mod = modifiers; }
            // UTF-8 literals reside in static image data until process exit.
            if (type == SDL_EVENT_TEXT_INPUT)
                fixed (byte* value = "Мира\0"u8) e.text.text = value;
            if (type == SDL_EVENT_TEXT_EDITING)
                fixed (byte* pending = "Ми\0"u8) e.edit.text = pending;
            if (!SDL_PushEvent(&e)) throw new InvalidOperationException("Cannot queue SDL input");
        }
        finally { SDL_free(windows); }
    }
}
