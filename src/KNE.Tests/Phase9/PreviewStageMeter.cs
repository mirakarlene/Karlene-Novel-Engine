// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Threading;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using Xunit;
using Image = System.Windows.Controls.Image;
using Point = System.Drawing.Point;
using Brushes = System.Windows.Media.Brushes;
using Rect = KNE.Graphics.Abstractions.Rect;
using Rectangle = KNE.Graphics.Abstractions.Rectangle;

namespace KNE.Tests.Phase9;

public sealed partial class PreviewEmbeddingTests
{
    private static async Task ProbeStage(string key, Grid area, Image output, DrawingFrame frame,
        SceneWindow gpu, PreviewTexture target)
    {
        const int x = 30, y = 21, size = 16;
        var dirty = new Int32Rect(x, y, size, size);
        DrawingFrame Mark(uint color)
        {
            Rect box = new(x, y, size, size);
            var draw = new Draw(box, box, new Rectangle(color));
            return frame with { Plan = frame.Plan.WithCommands(frame.Plan.Commands.Add(draw)) };
        }

        DrawingFrame[] frames = [Mark(0xff000000), Mark(0xffffffff)];
        // Intermediate shades cannot be mistaken for either final marker.
        var shades = Enumerable.Range(1, 15).Select(n => Mark(0xff000000u + (uint)n*0x101010u)).ToArray();
        DrawingFrame[][] batches = [[.. shades, frames[0]], [.. shades, frames[1]]];
        var origin = output.PointToScreen(new(0,0));
        var end = output.PointToScreen(new(output.ActualWidth, output.ActualHeight));
        double sx = (end.X - origin.X) / target.Image.PixelWidth;
        double sy = (end.Y - origin.Y) / target.Image.PixelHeight;
        var point = new Point((int)(origin.X + (x+8)*sx), (int)(origin.Y + (y+8)*sy));
        var offset = area.PointFromScreen(new(origin.X + x*sx, origin.Y + y*sy));
        var dpi = VisualTreeHelper.GetDpi(area);
        var marker = new Border
        {
            Width = size*sx/dpi.DpiScaleX, Height = size*sy/dpi.DpiScaleY,
            VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(offset.X, offset.Y, 0, 0)
        };
        var samples = new List<string>();
        using var pixel = new Bitmap(1,1);
        using var graphics = System.Drawing.Graphics.FromImage(pixel);
        var owner = new WindowInteropHelper(Window.GetWindow(area)).Handle;
        int ticks = 0;
        void Tick(object? sender, EventArgs args) => ticks++;
        area.Children.Add(marker);
        try
        {
            bool sync = Environment.GetEnvironmentVariable("KNE_EMBEDDING_SYNC") == "1";
            string[] routes = sync ? ["wpf", "full", "region", "pulse"] : ["wpf", "full", "region", "all", "latest"];
            foreach (var mode in Desktop ? new[] { "flush", sync ? "pixel" : "direct" } : new[] { "flush" })
            for (int pair = 0; pair < 5; pair++)
            foreach (var route in pair % 2 == 0 ? routes : routes.Reverse())
            {
                marker.Visibility = route == "wpf" ? Visibility.Visible : Visibility.Hidden;
                if (route == "pulse") CompositionTarget.Rendering += Tick;
                try
                {
                    await Task.Delay(70);
                    for (int i = 0; i < 10; i++)
                    {
                        if (Desktop) CheckForeground(area);
                        var current = frames[i%2];
                        int previous = ticks;
                        int before = target.Copies;
                        long start = Stopwatch.GetTimestamp();
                        if (route == "wpf") marker.Background = i%2 == 0 ? Brushes.Black : Brushes.White;
                        else if (route == "latest") target.PresentLatest(gpu, batches[i%2]);
                        else if (route == "all")
                        {
                            foreach (var snapshot in batches[i%2]) target.Present(() => gpu.Present(snapshot));
                        }
                        else target.Present(() => gpu.Present(current), route == "full" ? null : dirty);
                        long returned = Stopwatch.GetTimestamp();
                        await Dispatcher.Yield(DispatcherPriority.Loaded);
                        long dispatched = Stopwatch.GetTimestamp();

                        // Keep the dispatcher free. CopyFromScreen may itself
                        // wait for composition. Compare direct sampling against
                        // explicitly waiting for DWM and a no-readback control.
                        int polls = 0;
                        long first = 0;
                        long stop = await Task.Run(() =>
                        {
                            do
                            {
                                if (mode != "direct")
                                {
                                    Marshal.ThrowExceptionForHR(DwmFlush());
                                    if (polls++ == 0) first = Stopwatch.GetTimestamp();
                                    if (mode == "flush") return first;
                                }
                                Assert.True(Stopwatch.GetElapsedTime(start).TotalSeconds < 2, key + route);
                                Assert.Equal(owner, GetForegroundWindow());
                                Assert.Equal(owner, GetAncestor(WindowFromPoint(point), 2));
                                graphics.CopyFromScreen(point, Point.Empty, pixel.Size);
                                if (mode == "direct" && polls++ == 0) first = Stopwatch.GetTimestamp();
                                var c = pixel.GetPixel(0,0);
                                if (i%2 == 0 ? Math.Max(c.R, Math.Max(c.G,c.B)) < 5 :
                                    Math.Min(c.R, Math.Min(c.G,c.B)) > 250) break;
                            } while (true);
                            return Stopwatch.GetTimestamp();
                        });
                        Assert.Equal(route switch { "all" => 16, "wpf" => 0, _ => 1 }, target.Copies - before);
                        if (i < 2) continue;
                        double Ms(long t) => Stopwatch.GetElapsedTime(start, t).TotalMilliseconds;
                        samples.Add(FormattableString.Invariant($"{key} route={route} mode={mode} pair={pair} sample={i-2} submit={Ms(returned):F5} dispatch={Ms(dispatched):F5} first={Ms(first):F5} end={Ms(stop):F5} polls={polls} ticks={ticks-previous}"));
                    }
                }
                finally { if (route == "pulse") CompositionTarget.Rendering -= Tick; }
            }
        }
        finally { area.Children.Remove(marker); }
        Log(string.Join(Environment.NewLine, samples));
    }
}
#endif
