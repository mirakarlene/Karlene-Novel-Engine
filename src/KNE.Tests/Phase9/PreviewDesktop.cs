// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using Xunit;
using Brushes = System.Windows.Media.Brushes;
using Point = System.Drawing.Point;

namespace KNE.Tests.Phase9;

public sealed partial class PreviewEmbeddingTests
{
    private static bool Desktop => Folder != null && Environment.GetEnvironmentVariable("KNE_EMBEDDING_DESKTOP") == "1";

    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("dwmapi")] private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
    [DllImport("user32")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32")] private static extern nint GetAncestor(nint hwnd, uint flag);

    private static Point CheckForeground(Grid area)
    {
        var host = Window.GetWindow(area);
        var hwnd = new WindowInteropHelper(host).Handle;
        Assert.Equal(hwnd, GetForegroundWindow());
        var origin = area.PointToScreen(new(0,0));
        var end = area.PointToScreen(new(area.ActualWidth,area.ActualHeight));
        foreach (double x in new[] { origin.X + 2, (origin.X+end.X)/2, end.X - 2 })
        foreach (double y in new[] { origin.Y + 2, (origin.Y+end.Y)/2, end.Y - 2 })
            Assert.Equal(hwnd, GetAncestor(WindowFromPoint(new((int)x,(int)y)), 2)); // GA_ROOT
        return new((int)Math.Round(origin.X), (int)Math.Round(origin.Y));
    }

    private static async Task<byte[]?> CaptureHost(Grid area, string name)
    {
        if (!Desktop) return null;
        area.UpdateLayout();
        await Task.Delay(name.StartsWith("live-", StringComparison.Ordinal) ? 600 : 100);
        Marshal.ThrowExceptionForHR(DwmFlush());
        var origin = CheckForeground(area);
        var scale = VisualTreeHelper.GetDpi(area);
        var w = (int)Math.Round(area.ActualWidth * scale.DpiScaleX);
        var h = (int)Math.Round(area.ActualHeight * scale.DpiScaleY);
        using var bitmap = new Bitmap(w,h);
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
            graphics.CopyFromScreen(origin, Point.Empty, bitmap.Size);
        Assert.Equal(origin, CheckForeground(area));
        var data = bitmap.LockBits(new(0,0,w,h), System.Drawing.Imaging.ImageLockMode.ReadOnly,
            System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        try
        {
            var capture = BitmapSource.Create(w,h,96,96,PixelFormats.Bgr32,null,data.Scan0,h*data.Stride,data.Stride);
            Save(name, capture);
            // Screen captures are BGRX. Never compare the unused padding byte.
            var bytes = new byte[w*h*4];
            capture.CopyPixels(bytes, w*4, 0);
            for (int i = 3; i < bytes.Length; i += 4) bytes[i] = 255;
            return bytes;
        }
        finally { bitmap.UnlockBits(data); }
    }

    // Sample one changing pixel in a separate series so the slow desktop
    // readback never affects the paired publication timings. The observation
    // includes polling overhead and is not a measurement of panel scanout.
    private static async Task ObserveMarker(Grid area, FrameworkElement view, Grid reference, Border marker,
        DrawingFrame[] frames, SceneWindow gpu, PreviewTexture? target, string key)
    {
        using var pixel = new Bitmap(1,1);
        using var graphics = System.Drawing.Graphics.FromImage(pixel);
        foreach (bool control in new[] { true, false })
        {
            view.Visibility = control ? Visibility.Hidden : Visibility.Visible;
            reference.Visibility = control ? Visibility.Visible : Visibility.Hidden;
            await Task.Delay(100);
            var position = CheckForeground(area);
            position.Offset(6,6);
            for (int i = 0; i < 13; i++)
            {
                CheckForeground(area);
                var current = frames[i%2];
                var start = Stopwatch.GetTimestamp();
                if (control) marker.Background = i%2 == 0 ? Brushes.Black : Brushes.White;
                else if (target != null) target.Present(() => gpu.Present(current));
                else gpu.Present(current);
                await Dispatcher.Yield(DispatcherPriority.Loaded);
                int polls = 0;
                while (true)
                {
                    Assert.True(Stopwatch.GetElapsedTime(start).TotalSeconds < 2, $"{key} marker {control} {i}");
                    graphics.CopyFromScreen(position, Point.Empty, pixel.Size);
                    polls++;
                    var value = pixel.GetPixel(0,0);
                    if (i%2 == 0 ? value.R < 5 && value.G < 5 && value.B < 5 :
                        value.R > 250 && value.G > 250 && value.B > 250) break;
                    await Task.Delay(1);
                }
                double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (i > 0) Log(FormattableString.Invariant($"{key} marker={(control ? "WPF" : "GPU")} ms={elapsed:F4} polls={polls}"));
            }
            CheckForeground(area);
        }
    }
}
#endif
