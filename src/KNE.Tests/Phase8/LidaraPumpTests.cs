// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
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
    // Optional A/B trace of the STA wake, independent of GPU or capture
    // latency. Use the same absolute 60 Hz deadlines and skip missed ticks
    // on both paths. This does not claim that a frame reached the screen.
    [Fact]
    public Task AnimationWakeTrace() => OnVideoThread(async () =>
    {
        if (Environment.GetEnvironmentVariable("KNE_WAKE_TRACE") is not { Length: > 0 } file) return;
        var samples = new List<string> { "round,mode,tick,due100ns,wake100ns" };
        for (int round = 1; round <= 2; round++)
        foreach (bool precise in new[] { round == 2, round == 1 })
        {
            var clock = new CompositorClock();
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var timer = new DispatcherTimer(DispatcherPriority.Background);
            var watch = new Stopwatch();
            int tick = 0;
            long due = 0;
            FrameTimer? native = null;
            using var lifetime = native = FrameTimer.TryCreate(Wake);
            Assert.NotNull(native);
            void Wake()
            {
                var elapsed = watch.Elapsed.Ticks;
                timer.Stop();
                if (tick != 0) samples.Add($"{round},{(precise ? "paced" : "dispatcher")},{tick},{due},{elapsed}");
                tick = (int)(elapsed * 60 / TimeSpan.TicksPerSecond) + 1;
                if (tick > 240) { done.TrySetResult(); return; }
                due = (tick * TimeSpan.TicksPerSecond + 59) / 60;
                var remaining = TimeSpan.FromTicks(due) - watch.Elapsed;
                if (precise)
                {
                    if (!native!.Arm(clock.Delay(remaining, null)!.Value))
                        done.TrySetException(new InvalidOperationException("Timer unavailable"));
                }
                else
                {
                    timer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, Math.Ceiling(remaining.TotalMilliseconds)));
                    timer.Start();
                }
            }
            timer.Tick += (_, _) => Wake();
            watch.Start();
            Wake();
            try { await done.Task.WaitAsync(TimeSpan.FromSeconds(8)); }
            finally { timer.Stop(); }
        }
        File.WriteAllLines(file, samples);
    });

    [Fact]
    public void ScanAlignmentNeverPostponesGameplayTimeouts()
    {
        var clock = new CompositorClock();
        var frame = TimeSpan.FromMilliseconds(16);
        Assert.Null(clock.Delay(null, null));
        Assert.Equal(frame, clock.Delay(null, frame));
        Assert.Equal(frame, clock.Delay(frame, frame));
        Assert.Equal(TimeSpan.Zero, clock.Delay(frame, TimeSpan.Zero));
        Assert.Equal(-frame, clock.Delay(-frame, null));
        var choice = frame + TimeSpan.FromTicks(1);
        Assert.InRange(clock.Delay(frame, choice)!.Value, frame, choice);
    }

    [Fact]
    public Task QueuedFrameCannotConsumeNewDeadlineOrRepaintAfterClose() => OnVideoThread(async () =>
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17134)) return;
        int thread = Environment.CurrentManagedThreadId;
        int paints = 0;
        var fired = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using (var timer = FrameTimer.TryCreate(() =>
        {
            paints++;
            fired.TrySetResult(Environment.CurrentManagedThreadId);
        }))
        {
            Assert.NotNull(timer);
            // Hold the STA to leave the first notification queued, then
            // supersede it before yielding to the dispatcher.
            Assert.True(timer.Arm(TimeSpan.FromMilliseconds(1)));
            Thread.Sleep(30);
            Assert.True(timer.Arm(TimeSpan.FromSeconds(10)));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(0, paints);
            timer.Cancel();
            Assert.True(timer.Arm(TimeSpan.FromMilliseconds(10)));
            Assert.Equal(thread, await fired.Task.WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.True(timer.Arm(TimeSpan.FromMilliseconds(1)));
            Thread.Sleep(30);
        }
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Equal(1, paints);
    });

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    internal static extern bool Post(nint hwnd, uint message, nuint key, nint data);

    [GpuTheory]
    [InlineData(OutputMode.Vulkan)]
    [InlineData(OutputMode.OpenGL)]
    public Task DispatcherAndVideoShareOneThreadWithoutAWorker(OutputMode mode) => OnVideoThread(() => Exercise(mode));

    internal static Task OnVideoThread(Func<Task> run, int timeoutSeconds = 50)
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
        return done.Task.WaitAsync(TimeSpan.FromSeconds(timeoutSeconds));
    }

    private static async Task Exercise(OutputMode mode)
    {
        using var display = new SceneDisplay();
        using var window = display.Open(mode, "KNE pump", 1280, 720, default, hidden:true);
        window.Verify(default);
        var thread = Environment.CurrentManagedThreadId;
        var seen = new List<WindowInput>();
        Action? nextPage = null;
        var close = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var pump = new WindowPump(window, input =>
        {
            Assert.Equal(thread, Environment.CurrentManagedThreadId);
            seen.Add(input);
            if (input.Key == WindowKey.Home) nextPage!();
            if (input.Action == WindowAction.Close) close.TrySetResult();
        }, error => close.TrySetException(error));
        nextPage = pump.BeginInputScope;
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
        Assert.Contains(seen, i => i.Key == WindowKey.Home);
        Assert.DoesNotContain(seen, i => i.Key is WindowKey.Backspace or WindowKey.Delete);
        Assert.DoesNotContain(seen, i => i.Text == "X");
        PushInput(fresh: true);
        await Task.Delay(100);
        Assert.DoesNotContain(seen, i => i.Key == WindowKey.Delete);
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

    private static unsafe void PushInput(bool fresh = false)
    {
        int count;
        var windows = SDL_GetWindows(&count);
        Assert.Equal(1, count);
        var id = SDL_GetWindowID(windows[0]);
        SDL_free(windows);
        SDL_Event e = default;
        e.window.windowID = id;
        e.type = (uint)SDL_EVENT_WINDOW_FOCUS_GAINED;
        Assert.True(SDL_PushEvent(&e));
        if (!fresh)
        {
            // Home replaces the document midway through one batch. The next
            // edit belongs to the old document, but blur must still arrive.
            e.type = (uint)SDL_EVENT_KEY_DOWN;
            e.key.scancode = SDL_Scancode.SDL_SCANCODE_HOME;
            Assert.True(SDL_PushEvent(&e));
            e.key.scancode = SDL_Scancode.SDL_SCANCODE_BACKSPACE;
            Assert.True(SDL_PushEvent(&e));
            e.type = (uint)SDL_EVENT_TEXT_INPUT;
            fixed (byte* text = "X\0"u8)
            {
                e.text.text = text;
                Assert.True(SDL_PushEvent(&e));
            }
            e.type = (uint)SDL_EVENT_WINDOW_FOCUS_LOST;
            Assert.True(SDL_PushEvent(&e));
            return;
        }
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
        e.type = (uint)SDL_EVENT_KEY_DOWN;
        e.key.scancode = SDL_Scancode.SDL_SCANCODE_DELETE;
        Assert.True(SDL_PushEvent(&e));
    }
}
