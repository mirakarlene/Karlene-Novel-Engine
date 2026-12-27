// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using Xunit;
using Image = System.Windows.Controls.Image;

namespace KNE.Tests.Phase9;

public sealed partial class PreviewEmbeddingTests
{
    [EmbeddingTheory]
    [InlineData(1280, 800)]
    [InlineData(640, 480)]
    public Task SharedLatency(int width, int height) => RunProjectC(width, height, CompareStage);

    private static async Task CompareStage(SceneTestingWindow host)
    {
        var surface = host.SceneSurface;
        var area = surface.ViewportContent;
        var stage = surface.PreviewStage;
        var output = Assert.Single(stage.Children.OfType<Image>(), image => image.Source != null);
        Assert.Same(Brushes.Transparent, surface.SceneArea.OpacityMask);
        if (Desktop)
        {
            host.Topmost = true;
            host.Activate();
            var handle = new WindowInteropHelper(host).Handle;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (GetForegroundWindow() != handle) await Task.Delay(100, timeout.Token);
        }
        var live = await CaptureHost(area, $"live-{host.Width}");
        var scale = VisualTreeHelper.GetDpi(area);
        int width = (int)Math.Round(area.ActualWidth * scale.DpiScaleX);
        int height = (int)Math.Round(area.ActualHeight * scale.DpiScaleY);

        // Take the effect before Viewbox resampling. Rendering the entire grid
        // to an intermediate bitmap bakes its fractional margins into the frame.
        var bitmap = Assert.IsType<WriteableBitmap>(output.Source);
        Assert.Equal(PixelFormats.Pbgra32, bitmap.Format);
        int w = bitmap.PixelWidth, h = bitmap.PixelHeight;
        var pixels = new byte[4*w*h];
        bitmap.CopyPixels(pixels, 4*w, 0);
        Log($"window={host.Width}x{host.Height} dpi={scale.PixelsPerInchX} area={width}x{height} stage={w}x{h}");
        Assert.True(pixels.Distinct().Count() > 64);
        var source = Bgra(pixels);
        foreach (var api in new[] { OutputMode.Vulkan, OutputMode.OpenGL })
        {
            var key = $"{host.Width}-{api}";
            var target = Shared(api);
            using var display = new SceneDisplay { Probe = target };
            using var gpu = display.Open(api, "R05 stage", w, h, default, [new(Source, w, h, source)], hidden: true);
            using var texture = target;
            target.Attach(new WindowInteropHelper(host).Handle, w, h);
            var frame = Frame(w, h);
            try
            {
                // Preserve Stretch, Z order, clip, margins and DPI of the actual
                // shader layer. Only the producer of its pixels changes.
                target.Present(() => gpu.Present(frame));
                output.Source = target.Image;
                Log($"{key} {gpu.Device.Info.Adapter}");
                Compare(key + "-gpu", pixels, target.ReadPixels(), w, h);
                var actual = await CaptureHost(area, key + "-scene");
                Assert.Same(target.Image, output.Source);
                if (live != null) Compare(key + "-viewport", live, actual!, width, height);
                if (Folder != null)
                    await ProbeStage(key, area, output, frame, gpu, target);
                Assert.Same(target.Image, output.Source);
            }
            finally { output.Source = bitmap; }
        }
    }
}
#endif
