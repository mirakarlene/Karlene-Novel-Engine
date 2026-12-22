// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using SkiaSharp;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static class SceneComparison
{
    internal static int Delta(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second, int offset)
    {
        int delta = 0;
        for (int c = 0; c < 4; c++)
            delta = Math.Max(delta, Math.Abs(first[offset + c] - second[offset + c]));
        return delta;
    }

    internal static int Compare(string[] args)
    {
        if (args is not [_, _, _, _]) throw new ArgumentException("compare first second output");
        bool wpf = args[0] == "compare-wpf";
        bool text = File.Exists(Path.Combine(args[2], "glyphs.json"));
        if (!wpf && text != File.Exists(Path.Combine(args[1], "glyphs.json")))
            throw new InvalidDataException("Mismatched text modes");
        if (!wpf)
        {
            foreach (var input in text ? new[] { "input.json", "glyphs.json" } : ["input.json"])
                if (!File.ReadAllBytes(Path.Combine(args[1], input)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(args[2], input))))
                    throw new InvalidDataException("Different " + input);
        }
        Directory.CreateDirectory(args[3]);
        int failures = 0;
        string[] names = wpf ? ["projected"] : text ? ["dialogue", "controls", "typography", "projected"] : ["dialogue", "controls"];
        foreach (var name in names)
        {
            int width = name == "projected" ? 1265 : 1280, height = name == "projected" ? 682 : 720;
            byte[] Decode(string directory, string file)
            {
                using var png = SKBitmap.Decode(Path.Combine(directory, file + ".png"))
                    ?? throw new InvalidDataException($"Invalid PNG {file}");
                if (png.Width != width || png.Height != height) throw new InvalidDataException("Image dimensions");
                using var bitmap = png.Copy(SKColorType.Rgba8888);
                return bitmap.Bytes;
            }

            var first = Decode(args[1], wpf ? "dialogue" : name);
            var second = Decode(args[2], name);
            var diff = new byte[first.Length];
            int changed = 0, above = 0, maximum = 0, worst = 0;
            for (int i = 0; i < first.Length; i += 4)
            {
                int delta = Delta(first, second, i);
                if (delta > maximum) { maximum = delta; worst = i / 4; }
                if (delta != 0) changed++;
                // With no separate coverage mask, check every channel of every
                // pixel, including the transparent sprite edges and panel.
                if (delta > 1) above++;
                diff[i] = diff[i + 1] = diff[i + 2] = (byte)delta;
                diff[i + 3] = 255;
            }
            using var image = SKImage.FromPixelCopy(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque), diff);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = File.Create(Path.Combine(args[3], $"{name}-diff.png"));
            encoded.SaveTo(stream);
            Console.WriteLine($"{name} pixels={first.Length / 4} different={changed} max={maximum} above1={above} firstMax={worst % width},{worst / width}");
            failures += above;
        }
        return failures == 0 ? 0 : 1;
    }
}
