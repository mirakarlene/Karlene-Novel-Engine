// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;
using static KNE.Tests.WorkspaceTabsTests;

namespace KNE.Tests.Compatibility;

public sealed class EditorVisualReferenceTests
{
    [Fact]
    public Task ReferenceWorkspaceAtBothSizes() => Sta(async () =>
    {
        using var copy = new CompatibilityProject("C");
        using var graph = new CompatibilityProject("B");
        const string chapter = "game/scenes/chapter.knegraph";
        File.Copy(Path.Combine(graph.Root, chapter), Path.Combine(copy.Root, chapter));
        string? output = Environment.GetEnvironmentVariable("KNE_VISUAL_REFERENCE");
        var window = new MainWindow();
        try
        {
            await Invoke(window, "OpenProjectAsync", copy.Root, false);
            Render("files");
            await Invoke(window, "OpenScriptAsync", Path.Combine(copy.Root, chapter));
            var tabs = Find<TabControl>(window, "DocumentTabs");
            var editor = Assert.IsType<ScriptEditor>(Assert.IsType<TabItem>(tabs.SelectedItem).Tag);
            typeof(ScriptEditor).GetMethod("SelectNode", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(editor, ["line", true]);
            Render("graph");
            await Invoke(window, "OpenScriptAsync", Path.Combine(copy.Root, "game/scenes/main.krl"));
            Render("code");
        }
        finally { window.Close(); }

        void Render(string name)
        {
            var content = (FrameworkElement)window.Content;
            foreach (var (w, h) in new[] { (1100, 700), (1500, 950) })
            {
                content.Measure(new Size(w, h));
                content.Arrange(new Rect(0, 0, w, h));
                content.UpdateLayout();
                Assert.Equal(w, content.ActualWidth, 1);
                Assert.Equal(h, content.ActualHeight, 1);
                if (string.IsNullOrEmpty(output)) continue;
                // Vary the bitmap resolution only. This does not move a live HWND
                // between monitors or trigger a per-monitor DPI change in WPF.
                foreach (int scale in new[] { 100, 125, 150, 200 })
                {
                    int dpi = 96 * scale / 100;
                    var bitmap = new RenderTargetBitmap(w * scale / 100, h * scale / 100, dpi, dpi, PixelFormats.Pbgra32);
                    // Content has transparent outer margins normally filled by the Window.
                    var background = new DrawingVisual();
                    using (var dc = background.RenderOpen())
                        dc.DrawRectangle(window.Background, null, new Rect(0, 0, w, h));
                    bitmap.Render(background);
                    bitmap.Render(content);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    string dir = Directory.CreateDirectory(Path.Combine(output, $"{scale}-{w}")).FullName;
                    using var file = File.Create(Path.Combine(dir, name + ".png"));
                    encoder.Save(file);
                }
            }
        }
    });
}
