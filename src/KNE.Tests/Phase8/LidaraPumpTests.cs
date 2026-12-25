// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using System.Windows.Threading;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using SDL;
using static SDL.SDL3;
using static SDL.SDL_EventType;
using Xunit;

namespace KNE.Tests.Phase8;

public sealed class LidaraPumpTests
{
    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    internal static extern bool Post(nint hwnd, uint message, nuint key, nint data);

    [GpuTheory]
    [InlineData(OutputMode.Vulkan)]
    [InlineData(OutputMode.OpenGL)]
    public Task DispatcherAndVideoShareOneThreadWithoutAWorker(OutputMode mode) => OnVideoThread(() => Exercise(mode));

    internal static Task OnVideoThread(Func<Task> run)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try { await run(); done.TrySetResult(); }
                catch (Exception ex) { done.TrySetException(ex); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task.WaitAsync(TimeSpan.FromSeconds(50));
    }

    private static async Task Exercise(OutputMode mode)
    {
        using var display = new SceneDisplay();
        using var window = display.Open(mode, "KNE pump", 1280, 720, default, hidden:true);
        window.Verify(default);
        var thread = Environment.CurrentManagedThreadId;
        var seen = new List<WindowInput>();
        var close = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var pump = new WindowPump(window, input =>
        {
            Assert.Equal(thread, Environment.CurrentManagedThreadId);
            seen.Add(input);
            if (input.Action == WindowAction.Close) close.TrySetResult();
        }, error => close.TrySetException(error));
        window.Show();
        window.TextInput(true);
        var handle = window.NativeHandle;
        window.Resize(960, 540);
        await Task.Delay(100);
        // The desktop may refuse foreground activation. Inject keyboard and
        // focus events into SDL without directing keystrokes to other apps.
        // Keep the text pointer alive until SDL drains the event or shuts down.
        PushInput();
        await Task.Delay(100);
        Assert.True(Post(handle, 0x200, 0, (80 << 16) | 100));
        Assert.True(Post(handle, 0x201, 1, (80 << 16) | 100));
        Assert.True(Post(handle, 0x202, 0, (80 << 16) | 100));
        pump.Arm(TimeSpan.FromMilliseconds(20));
        await Task.Delay(200);
        Assert.True(Post(handle, 0x10, 0, 0));
        await close.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Contains(seen, i => i.Action == WindowAction.Resize);
        Assert.Contains(seen, i => i.Action == WindowAction.Repaint);
        Assert.Contains(seen, i => i.Key == WindowKey.Enter);
        Assert.Contains(seen, i => i.Action == WindowAction.Blur);
        Assert.Contains(seen, i => i.Text == "Я");
        Assert.True(seen.Any(i => i.Action == WindowAction.Release && i.X == 100 && i.Y == 80),
            string.Join(" ", seen.Select(i => $"{i.Action}/{i.X}/{i.Y}")));
    }

    private static unsafe void PushInput()
    {
        int count;
        var windows = SDL_GetWindows(&count);
        Assert.Equal(1, count);
        var id = SDL_GetWindowID(windows[0]);
        SDL_free(windows);
        SDL_Event e = default;
        e.window.windowID = id;
        e.type = (uint)SDL_EVENT_KEY_DOWN;
        e.key.scancode = SDL_Scancode.SDL_SCANCODE_RETURN;
        Assert.True(SDL_PushEvent(&e));
        e.type = (uint)SDL_EVENT_TEXT_INPUT;
        fixed (byte* text = "Я\0"u8)
        {
            e.text.text = text;
            Assert.True(SDL_PushEvent(&e));
        }
        e.type = (uint)SDL_EVENT_WINDOW_FOCUS_LOST;
        Assert.True(SDL_PushEvent(&e));
    }
}
