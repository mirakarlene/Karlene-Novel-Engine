// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using Xunit;
using Image = System.Windows.Controls.Image;
using Rect = KNE.Graphics.Abstractions.Rect;
using GpuImage = KNE.Graphics.Abstractions.Image;

namespace KNE.Tests.Phase9;

// A foreground-only diagnostic. Ordinary GPU jobs must not start an ETW
// session or compete with other tests for the active window.
public sealed class CompositionTheoryAttribute : TheoryAttribute
{
    public CompositionTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("KNE_GPU_TEST") != "1" ||
            Environment.GetEnvironmentVariable("KNE_EMBEDDING_DESKTOP") != "1" ||
            Environment.GetEnvironmentVariable("KNE_COMPOSITION") is not ("trace" or "plain"))
            Skip = "Run tools/Kne.EditorReference/Composition.ps1 on an interactive desktop";
    }
}

public sealed partial class PreviewEmbeddingTests
{
    [CompositionTheory]
    [InlineData(640, 480)]
    [InlineData(1280, 800)]
    public Task CompositionMotion(int width, int height) => RunProjectC(width, height, Motion, timeoutSeconds: 115);

    private static Process StartMonitor()
    {
        var path = Environment.GetEnvironmentVariable("KNE_EDITOR_PM")!;
        using var file = File.OpenRead(path);
        Assert.Equal("809C339627136CB618B1C702A330045614D90BED42A9A4C74F0D817D8142845A",
            Convert.ToHexString(SHA256.HashData(file)));
        int pid = Environment.ProcessId;
        return Process.Start(new ProcessStartInfo(path)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
            ArgumentList = { "--process_id", pid.ToString(), "--session_name", $"KNE-R05-{pid}",
                "--timed", "27", "--terminate_after_timed", "--no_console_stats", "--no_track_input",
                "--v1_metrics", "--qpc_time", "--output_file", Path.Combine(Folder!, "present.csv") }
        })!;
    }

    private static async Task Motion(SceneTestingWindow host)
    {
        Assert.True(Desktop);
        var area = host.SceneSurface.ViewportContent;
        var output = Assert.Single(host.SceneSurface.PreviewStage.Children.OfType<Image>(), i => i.Source != null);
        var hwnd = new WindowInteropHelper(host).Handle;
        host.Topmost = true;
        host.Activate();
        // Give the operator time to select the window before launching
        // PresentMon. None of the activation wait enters a measured segment.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        while (GetForegroundWindow() != hwnd) await Task.Delay(100, timeout.Token);
        await Task.Delay(600);
        CheckForeground(area);
        var source = Assert.IsType<WriteableBitmap>(output.Source);
        int w = source.PixelWidth, h = source.PixelHeight;
        var pixels = new byte[4*w*h];
        source.CopyPixels(pixels, 4*w, 0);
        var rgba = Bgra(pixels);
        var dpi = VisualTreeHelper.GetDpi(area).PixelsPerInchX;
        File.WriteAllText(Path.Combine(Folder!, "run.csv"), FormattableString.Invariant(
            $"pid,frequency,width,height,dpi,w,h,tier\n{Environment.ProcessId},{Stopwatch.Frequency},{host.ActualWidth},{host.ActualHeight},{dpi},{w},{h},{RenderCapability.Tier >> 16}\n"));
        using var monitor = Environment.GetEnvironmentVariable("KNE_COMPOSITION") == "trace" ? StartMonitor() : null;
        var errors = monitor?.StandardError.ReadToEndAsync();
        try
        {
            await Task.Delay(1100);
            foreach (var route in new[] { "WPF", "Vulkan", "OpenGL" })
            {
                if (monitor != null) Assert.False(monitor.HasExited);
                CheckForeground(area);
                if (route == "WPF")
                {
                    // SceneShaderPresenter copies the target transform to the
                    // output on each tick. Move the image inside a clipped
                    // drawing instead, leaving the presenter's layout intact.
                    var image = new ImageDrawing(source, new(0, 0, w * 1.125, h));
                    var group = new DrawingGroup { ClipGeometry = new RectangleGeometry(new(0,0,w,h)) };
                    group.Children.Add(image);
                    var drawing = new DrawingImage(group);
                    output.Source = drawing;
                    try
                    {
                        await TrackMotion(host, route, offset =>
                            image.Rect = new(-offset * w / 960d, 0, w * 1.125, h));
                        Assert.Same(drawing, output.Source);
                    }
                    finally { output.Source = source; }
                    continue;
                }

                var api = Enum.Parse<OutputMode>(route);
                var target = Shared(api);
                using var display = new SceneDisplay { Probe = target };
                using var gpu = display.Open(api, "R05 motion", w, h, default, [new(Source, w, h, rgba)], hidden: true);
                using var texture = target;
                target.Attach(hwnd, w, h);
                var frame = Frame(w, h);
                // Pan the same source through a viewport 8/9 of its expanded
                // width. Prepare the plans before measuring the handoff.
                var plans = Enumerable.Range(0, 121).Select(offset =>
                {
                    Rect bounds = new(-offset * w / 960f, 0, w * 1.125f, h);
                    Draw image = new(bounds, new(0,0,w,h), new GpuImage(Source));
                    return frame with { Plan = frame.Plan.WithCommands([image]) };
                }).ToArray();
                try
                {
                    target.Present(() => gpu.Present(plans[0]));
                    output.Source = target.Image;
                    await TrackMotion(host, route, offset => target.Present(() => gpu.Present(plans[offset])));
                    Assert.Same(target.Image, output.Source);
                }
                finally { output.Source = source; }
            }
            CheckForeground(area);
            if (monitor != null) Assert.False(monitor.HasExited, "PresentMon ended before the last segment");
        }
        finally
        {
            // Let the private, time-limited session drain even on a lost focus.
            if (monitor != null)
            {
                await monitor.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
                var log = await errors!;
                File.WriteAllText(Path.Combine(Folder!, "present.log"), log);
                Assert.True(monitor.ExitCode == 0, log);
                Assert.True(File.Exists(Path.Combine(Folder!, "present.csv")), log);
            }
        }
    }

    private static async Task TrackMotion(Window host, string route, Action<int> draw)
    {
        var data = new List<(long stamp, int frame, long submit, long end, int gen0)>(2048);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        long hz = Stopwatch.Frequency, start = Stopwatch.GetTimestamp(), begin = start + hz, end = begin + 5*hz;
        int previous = -1;
        var last = TimeSpan.MinValue;
        void Render(object? sender, EventArgs args)
        {
            try
            {
                var current = ((RenderingEventArgs)args).RenderingTime;
                if (current == last || done.Task.IsCompleted) return;
                last = current;
                long stamp = Stopwatch.GetTimestamp();
                if (stamp >= end) { done.TrySetResult(); return; }
                if (!host.IsActive || !host.IsVisible || host.WindowState == WindowState.Minimized)
                    throw new InvalidOperationException("Inactive preview");
                // Advance by elapsed time, not callback count. Never catch up
                // with a burst. Unchanged ticks must not incur another upload.
                int frame = (int)((stamp - start)*60/hz);
                long submit = 0, returned = 0;
                if (frame != previous)
                {
                    submit = Stopwatch.GetTimestamp();
                    draw(120 - Math.Abs(frame % 240 - 120));
                    returned = Stopwatch.GetTimestamp();
                    previous = frame;
                }
                data.Add((stamp, frame, submit, returned, GC.CollectionCount(0)));
            }
            catch (Exception error) { done.TrySetException(error); }
        }
        CompositionTarget.Rendering += Render;
        try { await done.Task.WaitAsync(TimeSpan.FromSeconds(8)); }
        finally { CompositionTarget.Rendering -= Render; }
        Assert.Contains(data, p => p.stamp >= begin && p.submit > 0);
        File.WriteAllLines(Path.Combine(Folder!, route + ".csv"),
            new[] { "start,begin,end,stamp,frame,submit,returned,gen0" }.Concat(data.Select(d =>
                $"{start},{begin},{end},{d.stamp},{d.frame},{d.submit},{d.end},{d.gen0}")));
        await Task.Delay(250);
    }
}
#endif
