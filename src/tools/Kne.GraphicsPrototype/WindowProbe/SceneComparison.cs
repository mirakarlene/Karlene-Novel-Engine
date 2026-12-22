// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using SkiaSharp;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static class SceneComparison
{
    internal static int Compare(string[] args)
    {
        if (args is not [_, _, _, _]) throw new ArgumentException("compare first second output");
        if (!File.ReadAllBytes(Path.Combine(args[1], "input.json")).AsSpan()
            .SequenceEqual(File.ReadAllBytes(Path.Combine(args[2], "input.json"))))
            throw new InvalidDataException("Different frame inputs");
        Directory.CreateDirectory(args[3]);
        int failures = 0;
        foreach (var name in new[] { "dialogue", "controls" })
        {
            byte[] Decode(string directory)
            {
                using var png = SKBitmap.Decode(Path.Combine(directory, name + ".png"));
                if (png.Width != 1280 || png.Height != 720) throw new InvalidDataException("Image dimensions");
                using var bitmap = png.Copy(SKColorType.Rgba8888);
                return bitmap.Bytes;
            }

            var first = Decode(args[1]);
            var second = Decode(args[2]);
            var diff = new byte[first.Length];
            int changed = 0, above = 0, maximum = 0, worst = 0;
            for (int i = 0; i < first.Length; i += 4)
            {
                int delta = 0;
                for (int c = 0; c < 4; c++)
                    delta = Math.Max(delta, Math.Abs(first[i + c] - second[i + c]));
                if (delta > maximum) { maximum = delta; worst = i / 4; }
                if (delta != 0) changed++;
                // No glyph masks in this stage. Check every channel of every
                // pixel, including the transparent sprite edges and panel.
                if (delta > 1) above++;
                diff[i] = diff[i + 1] = diff[i + 2] = (byte)delta;
                diff[i + 3] = 255;
            }
            using var image = SKImage.FromPixelCopy(new SKImageInfo(1280, 720, SKColorType.Rgba8888, SKAlphaType.Opaque), diff);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = File.Create(Path.Combine(args[3], $"{name}-diff.png"));
            encoded.SaveTo(stream);
            Console.WriteLine($"{name} pixels={first.Length / 4} different={changed} max={maximum} above1={above} firstMax={worst % 1280},{worst / 1280}");
            failures += above;
        }
        return failures == 0 ? 0 : 1;
    }
}
