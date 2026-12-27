// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using KNE.Tests.Phase8;
using SDL;
using static SDL.SDL3;
using static SDL.SDL_EventType;
using Xunit;

namespace KNE.Tests.Phase9;

public sealed partial class LidaraPreviewTests
{
    private static unsafe SDL_WindowID Id(nint handle)
    {
        int count;
        var windows = SDL_GetWindows(&count);
        try
        {
            for (int i = 0; i < count; i++)
                if (SDL_GetPointerProperty(SDL_GetWindowProperties(windows[i]), SDL_PROP_WINDOW_WIN32_HWND_POINTER, 0) == handle)
                    return SDL_GetWindowID(windows[i]);
            throw new InvalidOperationException("No matching SDL window");
        }
        finally { SDL_free(windows); }
    }

    private static unsafe void Push(SDL_WindowID id, SDL_EventType type, SDL_Scancode key = default, int x = 0, int y = 0)
    {
        SDL_Event e = default;
        e.type = (uint)type;
        e.window.windowID = id;
        if (type == SDL_EVENT_KEY_DOWN) e.key.scancode = key;
        if (type is SDL_EVENT_MOUSE_BUTTON_DOWN or SDL_EVENT_MOUSE_BUTTON_UP)
        {
            e.button.button = 1;
            e.button.x = x;
            e.button.y = y;
        }
        // Literal UTF-8 data stays in the assembly until all mailboxes drain.
        fixed (byte* text = "Привет\0"u8)
        {
            if (type == SDL_EVENT_TEXT_INPUT) e.text.text = text;
            Assert.True(SDL_PushEvent(&e));
        }
    }

    [GpuTheory]
    [InlineData(OutputMode.Vulkan)]
    [InlineData(OutputMode.OpenGL)]
    public Task RoutingSurvivesRebindingAndClosingThePoller(OutputMode mode) => LidaraPumpTests.OnVideoThread(async () =>
    {
        using var display = new SceneDisplay();
        using var peer = new SceneDisplay();
        using var first = display.Open(mode, "first", 640, 480, default, hidden: true);
        using var second = peer.Open(mode, "second", 640, 480, default, hidden: true);
        var a = Id(first.NativeHandle);
        var b = Id(second.NativeHandle);
        List<WindowInput> one = [], two = [];
        using var left = first.Observe(() => { });
        using var old = second.Observe(() => { });
        while (left.Drain(one.Add)) { }
        Push(b, SDL_EVENT_TEXT_INPUT);
        while (left.Drain(one.Add)) { }
        Push(b, SDL_EVENT_KEY_DOWN, SDL_Scancode.SDL_SCANCODE_DELETE);
        old.Dispose();
        // One stale input is already in the old mailbox and the other is
        // still in SDL. Neither belongs to the new subscription on this id.
        await Task.Delay(5);
        var woke = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var right = second.Observe(() => woke.TrySetResult());
        Push(a, SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED);
        for (int i = 0; i < 145; ++i)
            Push(b, SDL_EVENT_KEY_DOWN, SDL_Scancode.SDL_SCANCODE_HOME);
        Push(b, SDL_EVENT_TEXT_INPUT);
        Push(a, SDL_EVENT_WINDOW_CLOSE_REQUESTED);
        while (left.Drain(one.Add)) { }
        while (right.Drain(two.Add)) { }
        Assert.Contains(one, i => i.Action == WindowAction.Resize);
        Assert.Contains(one, i => i.Action == WindowAction.Close);
        Assert.DoesNotContain(one, i => i.Action is WindowAction.Text or WindowAction.Key);
        Assert.DoesNotContain(two, i => i.Key == WindowKey.Delete || i.Action == WindowAction.Close);
        Assert.Equal(145, two.Count(i => i.Key == WindowKey.Home));
        Assert.Equal("Привет", Assert.Single(two.Where(i => i.Action == WindowAction.Text)).Text);
        Assert.True(woke.Task.IsCompleted);
        first.Dispose();
        display.Dispose();
        second.Verify(default);
        using var third = peer.Open(mode, "third", 640, 480, default, hidden: true);
        using var last = third.Observe(() => { });
        List<WindowInput> three = [];
        Push(b, SDL_EVENT_KEY_DOWN, SDL_Scancode.SDL_SCANCODE_END);
        Push(default, SDL_EVENT_QUIT);
        while (right.Drain(two.Add)) { }
        while (last.Drain(three.Add)) { }
        Assert.Contains(two, i => i.Key == WindowKey.End);
        Assert.Single(two, i => i.Action == WindowAction.Close);
        Assert.Single(three, i => i.Action == WindowAction.Close);
        Assert.DoesNotContain(three, i => i.Action == WindowAction.Key);
    });
}
#endif
