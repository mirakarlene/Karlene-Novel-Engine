// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using SkiaSharp;

namespace Kne.EditorRecovery;

internal static partial class Recovery
{
    private readonly record struct Area(int X, int Y, int Width, int Height)
    {
        public bool Contains(int x, int y) => x >= X && x < X + Width && y >= Y && y < Y + Height;
    }

    private static void CompareFrames(string layers, string visible, string reference, string output, bool strict)
    {
        var failed = new List<string>();
        Directory.CreateDirectory(output);
        using var report = File.CreateText(Path.Combine(output, "pixels.csv"));
        report.WriteLine("pair,pixels,different,over1,maxR,maxG,maxB");
        static string Folder(string path, string api) => Directory.GetDirectories(path, api + "-*").Single();
        foreach (int width in new[] { 1100, 1500 })
        {
            int height = width == 1100 ? 700 : 950;
            foreach (int scale in new[] { 100, 125, 150, 200 })
            {
                string key = $"{scale}-{width}";
                string path = Path.Combine(layers, key);
                foreach (string screen in new[] { "files", "graph", "code" })
                {
                    string vk = Folder(path, "Vulkan"), gl = Folder(path, "OpenGL");
                    int w = width * scale / 100, h = height * scale / 100;
                    Compare($"{key}-{screen}-api", vk, screen, gl, screen, w, h, checkApi: true);
                    foreach (string api in new[] { "Vulkan", "OpenGL" })
                        Compare($"{key}-{screen}-WPF-{api}", Path.Combine(reference, key), screen,
                            Folder(path, api), screen, w, h);
                }
            }

            if (visible == "-") continue;
            string run = Path.Combine(visible, width.ToString());
            string vulkan = Folder(run, "Vulkan"), openGl = Folder(run, "OpenGL");
            using var geometry = JsonDocument.Parse(File.ReadAllText(Path.Combine(vulkan, "boxes.json")));
            var node = geometry.RootElement;
            var child = node.GetProperty("child").Deserialize<Area>();
            var rows = node.GetProperty("boxes").Deserialize<Area[]>()!;
            Check(rows.Length == 5 && rows.All(r => r.Width > 0 && r.Height > 0 && child.Contains(r.X, r.Y)
                && child.Contains(r.X + r.Width - 1, r.Y + r.Height - 1)), "Menu outside preview");
            Check(File.ReadAllText(Path.Combine(openGl, "boxes.json")) == node.GetRawText(), "Different layout");
            var menu = new Area(rows[0].X, rows[0].Y, rows[0].Width, rows.Sum(r => r.Height));
            Check(rows.Select((r, i) => r == rows[0] with { Y = menu.Y + i * r.Height }).All(x => x), "Menu gaps");
            // Desktop images use the actual display scale, independently of the synthetic matrix.
            using var sample = SKBitmap.Decode(Path.Combine(vulkan, "menu.png"));
            int pw = sample.Width, ph = sample.Height;
            Check(pw * height == ph * width && child.X + child.Width <= pw && child.Y + child.Height <= ph,
                "Invalid client or preview size");
            Compare($"{width}-host-api", vulkan, "host-menu", openGl, "host-menu", pw, ph, checkApi: true);
            bool linear = File.Exists(Path.Combine(vulkan, "linear-menu.png"));
            Check(linear == File.Exists(Path.Combine(openGl, "linear-menu.png")), "Missing FP16 pair");
            if (strict && !linear) failed.Add($"{width}: missing linear capture");
            foreach (string prefix in linear ? new[] { "", "linear-" } : new[] { "" })
            {
                foreach (string stage in new[] { "first", "scene", "menu", "restored" })
                    Compare($"{width}-{prefix}{stage}-api", vulkan, prefix + stage, openGl, prefix + stage, pw, ph,
                        checkApi: prefix.Length != 0);
                Compare($"{width}-{prefix}preview-api", vulkan, prefix + "scene", openGl, prefix + "scene", pw, ph, child);
                Compare($"{width}-{prefix}parent-api", vulkan, prefix + "scene", openGl, prefix + "scene", pw, ph, exclude: child);
                foreach (string api in new[] { "Vulkan", "OpenGL" })
                {
                    string path = Folder(run, api);
                    string key = $"{width}-{prefix}{api}";
                    string scene = prefix + "scene", popup = prefix + "menu";
                    Compare(key + "-rows", path, "host-menu", path, popup, pw, ph, menu);
                    int progress = Compare(key + "-next", path, prefix + "first", path, scene, pw, ph, child);
                    int covered = Compare(key + "-change", path, scene, path, popup, pw, ph, menu);
                    int other = Compare(key + "-outside", path, scene, path, popup, pw, ph, child, menu);
                    int stale = Compare(key + "-return", path, scene, path, prefix + "restored", pw, ph, child);
                    // The fixture is static between clicks. A blank capture or a menu
                    // behind the child would also have a perfect Escape comparison.
                    Check(progress > 0 && covered > 0 && other == 0 && stale == 0, "Review R05 maps for " + key);
                }
            }
        }

        // WPF has a different layout. GDI compresses HDR content differently
        // across swapchain formats. Keep both in the report, never mix them
        // with like-for-like API comparisons. Finish all maps before failing.
        if (strict && failed.Count != 0)
        {
            Console.Error.WriteLine("Strict API comparison failed: " + string.Join(", ", failed));
            Environment.ExitCode = 1;
        }

        // Maps are in client coordinates. Red marks a strict failure, cyan a single
        // quantization step. The CSV counts every changed pixel once, regardless of channels.
        int Compare(string name, string left, string a, string right, string b, int w, int h,
            Area? region = null, Area? exclude = null, bool checkApi = false)
        {
            byte[] Read(string dir, string stage)
            {
                using var bmp = SKBitmap.Decode(Path.Combine(dir, stage + ".png"));
                Check(bmp is { ColorType: SKColorType.Bgra8888 } && bmp.Width == w && bmp.Height == h
                    && bmp.RowBytes == 4 * w, $"Unexpected bitmap {dir}/{stage}");
                return bmp!.Bytes;
            }
            byte[] first = Read(left, a), second = Read(right, b), map = new byte[first.Length];
            int pixels = 0, changed = 0, over = 0, red = 0, green = 0, blue = 0;
            Area box = region ?? new Area(0, 0, w, h);
            for (int y = box.Y; y < box.Y + box.Height; y++)
            for (int x = box.X; x < box.X + box.Width; x++)
            {
                if (exclude?.Contains(x, y) == true) continue;
                pixels++;
                int i = (w * y + x) * 4;
                int db = Math.Abs(first[i] - second[i]);
                int dg = Math.Abs(first[i+1] - second[i+1]);
                int dr = Math.Abs(first[i+2] - second[i+2]);
                int delta = Math.Max(db, Math.Max(dg, dr));
                if (delta == 0) continue;
                changed++;
                red = Math.Max(red, dr);
                green = Math.Max(green, dg);
                blue = Math.Max(blue, db);
                if (delta > 1) { over++; map[i+2] = 255; }
                else map[i] = map[i+1] = 255;
            }
            report.WriteLine($"{name},{pixels},{changed},{over},{red},{green},{blue}");
            if (checkApi && over != 0) failed.Add($"{name} ({over})");
            SavePixels(output, name, map, w, h);
            return over;
        }
    }
}
