// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;

namespace KNE.Tests.Phase4;

internal static class FrameCoordinates
{
    internal static ShellTrace Observe(GameWindow window, int width, int height)
    {
        var trace = new ShellTrace($"C-{width}");
        var stage = window.GameStage;
        var actor = window.CharacterImage;
        var menu = window.PauseButton;
        var panel = window.DialoguePanel;
        var input = PresentationTests.Session(window).AsRuntimeSession().Snapshot;
        var center = menu.TranslatePoint(new Point(menu.ActualWidth / 2, menu.ActualHeight / 2), stage);
        var client = stage.TranslatePoint(center, window);
        var dpi = VisualTreeHelper.GetDpi(window);
        var device = window.PointToScreen(client);
        var roundTrip = window.PointFromScreen(new Point(Math.Round(device.X), Math.Round(device.Y)));
        Assert.InRange(Math.Abs(client.X - roundTrip.X) * dpi.DpiScaleX, 0, 1);
        Assert.InRange(Math.Abs(client.Y - roundTrip.Y) * dpi.DpiScaleY, 0, 1);
        Assert.True(window.InputHitTest(roundTrip) is DependencyObject hit && (hit == menu || menu.IsAncestorOf(hit)));
        trace.Record("dialogue", new { width, height, input.Story.Text, Applied = window.DialogueText.Text.ReplaceLineEndings("\n"),
            window.DialogueText.FontSize, stage.ActualWidth, stage.ActualHeight, actor.Width,
            Side = actor.HorizontalAlignment.ToString(), panel.Height, stage.ClipToBounds }, 1);

        // Render the actual retained visual in scene units. These DPI targets
        // are independent of the monitor. Do not compare OS window chrome or glyph pixels.
        foreach (int target in new[] { 96, 144 })
        {
            double scale = target / 96d;
            var bitmap = new RenderTargetBitmap((int)Math.Round(stage.ActualWidth * scale),
                (int)Math.Round(stage.ActualHeight * scale), target, target, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen())
                drawing.DrawRectangle(new VisualBrush(stage), null, new Rect(stage.RenderSize));
            bitmap.Render(visual);
            int x = (int)Math.Round(center.X * scale), y = (int)Math.Round(center.Y * scale);
            var pixel = new byte[4];
            bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
            Assert.NotEqual(0, pixel[3]);
            var local = stage.TranslatePoint(new Point(x / scale, y / scale), menu);
            Assert.True(new Rect(menu.RenderSize).Contains(local));
            var origin = panel.TranslatePoint(new Point(), stage);
            trace.Record("raster", new { target, bitmap.PixelWidth, bitmap.PixelHeight, x, y,
                PanelX = Math.Round(origin.X * scale), PanelY = Math.Round(origin.Y * scale) }, 1);
        }
        if (Environment.GetEnvironmentVariable("KNE_PHASE4_TIMINGS") is { Length: > 0 } path)
        {
            using var stream = new StreamWriter(new FileStream(Path.Combine(path, $"C-{width}.tsv"), FileMode.CreateNew));
            stream.WriteLine("dpiX\tdpiY\tclientX\tclientY\tstageX\tstageY\twidth\theight");
            stream.WriteLine(FormattableString.Invariant($"{dpi.PixelsPerInchX}\t{dpi.PixelsPerInchY}\t{client.X}\t{client.Y}\t{center.X}\t{center.Y}\t{window.ActualWidth}\t{window.ActualHeight}"));
        }
        return trace;
    }
}
