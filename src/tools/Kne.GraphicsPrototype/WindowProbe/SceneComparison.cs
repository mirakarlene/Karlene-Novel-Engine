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

    private static void CheckPhases(string directory)
    {
        // The two graphs consume the same opaque scene. Undo inversion
        // and independently check the alternating 0.6/1 mask at pixel
        // centres, including the text, panel and actor, not just the sky.
        using var inverted = SKBitmap.Decode(Path.Combine(directory, "C-effect.png"));
        using var zero = SKBitmap.Decode(Path.Combine(directory, "Cmotion-effect.png"));
        using var half = SKBitmap.Decode(Path.Combine(directory, "Cmotion-motion.png"));
        if (inverted == null || zero == null || half == null ||
            new[] { inverted, zero, half }.Any(b => b.Width != 1280 || b.Height != 720))
            throw new InvalidDataException("Expected 1280x720 effects");
        var a = inverted.Bytes;
        var b = zero.Bytes;
        var c = half.Bytes;
        for (int i = 0; i < a.Length; i += 4)
        {
            bool even = (i / (1280 * 4)) % 2 == 0;
            for (int j = i; j < i + 3; j++)
            {
                int source = 255 - a[j];
                if (Math.Abs(source * (even ? .6 : 1) - b[j]) > 1 ||
                    Math.Abs(source * (even ? 1 : .6) - c[j]) > 1)
                    throw new InvalidDataException("Wrong phase at pixel " + i / 4);
            }
        }
    }

    internal static int Compare(string[] args)
    {
        if (args is not [_, _, _, _]) throw new ArgumentException("compare first second output");
        bool wpf = args[0] == "compare-wpf";
        bool motion = File.Exists(Path.Combine(args[2], "Cmotion-motion.png"));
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
        if (args[0] == "compare-sessions")
            names = ["dialogue", "effect", "menu", "preview-1", "preview-2", "preview-3"];
        else if (motion)
        {
            string[] projected = ["projected-C-effect", "projected-Cmotion-effect", "projected-Cmotion-motion"];
            names = wpf ? projected : ["C-dialogue", "C-effect", "C-menu", "Cmotion-dialogue",
                "Cmotion-effect", "Cmotion-motion", "Cmotion-menu", .. projected];
            if (!wpf) { CheckPhases(args[1]); CheckPhases(args[2]); }
        }
        foreach (var name in names)
        {
            bool client = name.StartsWith("projected", StringComparison.Ordinal);
            bool preview = name.StartsWith("preview-", StringComparison.Ordinal);
            int width = client ? 1265 : preview ? 960 : 1280;
            int height = client ? 682 : preview ? 540 : 720;
            byte[] Decode(string directory, string file)
            {
                using var png = SKBitmap.Decode(Path.Combine(directory, file + ".png"))
                    ?? throw new InvalidDataException($"Invalid PNG {file}");
                if (png.Width != width || png.Height != height) throw new InvalidDataException("Image dimensions");
                using var bitmap = png.Copy(SKColorType.Rgba8888);
                return bitmap.Bytes;
            }

            string reference = wpf ? "dialogue" : name;
            if (wpf && motion)
            {
                var parts = name.Split('-');
                reference = Path.Combine(parts[1] + "-1280", parts[2]);
            }
            var first = Decode(args[1], reference);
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
            if (wpf && text && !motion) TextAudit.Compare(args[1],args[2],args[3],diff,width,height);
            if (wpf && text && motion)
                TextAudit.Filtered(Path.Combine(args[1], Path.GetDirectoryName(reference)!, "scene.json"),
                    Path.GetFileName(reference), Path.Combine(args[3], $"{name}-areas.csv"), diff, width, height);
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
