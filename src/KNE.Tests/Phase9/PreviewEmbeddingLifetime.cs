// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Backends;
using KNE.Graphics.Output;
using KNE.Tests.Phase8;
using Xunit;

namespace KNE.Tests.Phase9;

public sealed partial class PreviewEmbeddingTests
{
    [DllImport("user32")] private static extern uint GetGuiResources(nint process, uint type);

    [EmbeddingTheory]
    [InlineData(OutputMode.Vulkan, false)]
    [InlineData(OutputMode.Vulkan, true)]
    [InlineData(OutputMode.OpenGL, false)]
    [InlineData(OutputMode.OpenGL, true)]
    public Task AttachAndRetireOnOneDevice(OutputMode api, bool shared) => LidaraPumpTests.OnVideoThread(async () =>
    {
        // Cross the default 64 MiB idle texture budget well before step 60.
        // Otherwise 90 small frames look like a leak without testing eviction.
        const int w = 768, h = 432;
        var grid = new Grid();
        using var root = new HwndSource(new HwndSourceParameters("R05 lifecycle", w, h)
        {
            WindowStyle = unchecked((int)0x80000000), PositionX = 0, PositionY = 0
        }) { RootVisual = grid };
        var size = new Size(w / VisualTreeHelper.GetDpi(grid).DpiScaleX, h / VisualTreeHelper.GetDpi(grid).DpiScaleY);
        grid.Measure(size);
        grid.Arrange(new System.Windows.Rect(size));
        var name = $"{api}-{(shared ? "shared" : "native")}";
        var pixels = new byte[w*h*4];
        Array.Fill(pixels, (byte)255);

        for (int generation = 0; generation < 2; generation++)
        {
            var target = shared ? Shared(api) : null;
            OutputDiagnostics probe = target != null ? target : new PreviewCapture(api);
            using (var display = new SceneDisplay { Probe = probe })
            using (var gpu = display.Open(api, "lifetime", w, h, default, [new(Source, w, h, pixels)], hidden: true))
            using (var events = gpu.Observe(() => { }))
            using (target)
            {
                target?.Attach(root.Handle,w,h);
                List<WeakReference> detached = [];
                int count = generation == 0 ? 90 : 1;
                for (int revision = 1; revision <= count; revision++)
                {
                    pixels[0] = (byte)revision;
                    gpu.ReplaceImages([new(Source with { Revision = revision },w,h,pixels)]);
                    detached.Add(Attach(grid, gpu, target, Frame(w,h,revision)));
                    while (events.Drain(_ => { })) { }
                    Assert.Empty(grid.Children);
                    if (revision % 30 != 0 && revision != count) continue;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    // Isolated reachability check only. Never force collections
                    // in the publication measurements or in the editor.
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    int alive = detached.Count(reference => reference.IsAlive);
                    using var process = Process.GetCurrentProcess();
                    string gpuBytes = "";
#if KNE_LIDARA_EXPORT
                    string Counter(string kind) => GpuMemory.Read(kind).TryGetValue(process.Id, out long bytes)
                        ? bytes.ToString() : "unavailable";
                    gpuBytes = $" dedicated={Counter("Dedicated")} shared={Counter("Shared")}";
#endif
                    var stats = gpu.Device.Resources.Stats;
                    Log($"{name} generation={generation} revision={revision} alive={alive} handles={process.HandleCount} threads={process.Threads.Count} user={GetGuiResources(process.Handle,1)} gdi={GetGuiResources(process.Handle,0)} working={process.WorkingSet64} private={process.PrivateMemorySize64}{gpuBytes} idle={stats.Idle} evictions={stats.Evictions}");
                    Assert.InRange(stats.Idle,0,new MemoryLimits().Optional);
                    if (revision >= 60) Assert.True(stats.Evictions > 0);
                    Assert.InRange(alive,0,1);
                }
                if (target != null) Assert.Equal(count,target.Copies);
                gpu.Device.Drain();
                gpu.Device.Resources.Trim(0);
                Assert.Equal(0, gpu.Device.Resources.Stats.Idle);
            }
            Assert.True(probe.Log.Balanced);
        }
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Attach(Grid grid, SceneWindow gpu, PreviewTexture? target, DrawingFrame frame)
    {
        using var child = target == null ? new PreviewChild(gpu.NativeHandle) : null;
        FrameworkElement view = child != null ? child : new System.Windows.Controls.Image { Source = target!.Image, Stretch = Stretch.Fill };
        grid.Children.Add(view);
        try
        {
            grid.UpdateLayout();
            if (target == null) gpu.Present(frame);
            else target.Present(() => gpu.Present(frame));
        }
        finally { grid.Children.Remove(view); }
        return new(view);
    }
}
#endif
