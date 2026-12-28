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
    internal static void CheckSize(SceneWindow window, long version)
    {
        var view = version == 4 ? window.Resize(640, 360) : window.Metrics();
        int width = (int)Math.Round(view.Width * view.DpiX);
        int height = (int)Math.Round(view.Height * view.DpiY);
        if ((width, height) != (version < 4 ? (1280, 720) : (640, 360)))
            throw new InvalidDataException($"Unexpected A-min viewport {width}x{height}");
        if (version is 1 or 4) Console.WriteLine($"viewport {width}x{height} scale={view.DpiX}");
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

    private static void Enter() => Push(SDL_EVENT_KEY_DOWN, SDL_Scancode.SDL_SCANCODE_RETURN);
    internal static void Close() => Push(SDL_EVENT_WINDOW_CLOSE_REQUESTED);

    private static void Push(SDL_EventType type, SDL_Scancode key = default)
    {
        int count;
        var windows = SDL_GetWindows(&count);
        try
        {
            if (count != 1) throw new InvalidOperationException("Expected one player window");
            SDL_Event e = default;
            e.window.windowID = SDL_GetWindowID(windows[0]);
            e.type = (uint)type;
            if (type == SDL_EVENT_KEY_DOWN) e.key.scancode = key;
            if (!SDL_PushEvent(&e)) throw new InvalidOperationException("Cannot queue SDL input");
        }
        finally { SDL_free(windows); }
    }
}
