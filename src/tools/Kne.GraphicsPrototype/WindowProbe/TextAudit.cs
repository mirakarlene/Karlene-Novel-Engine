// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Typography;

namespace Kne.GraphicsPrototype.WindowProbe;

// Read the WPF evidence only after both native outputs have been captured.
// The panel, buttons, labels and background form a disjoint partition.
internal static class TextAudit
{
    private sealed class Area
    {
        public int Pixels, Changed, Above, Max, X = -1, Y = -1;
        public void Add(int x, int y, int delta)
        {
            Pixels++;
            if (delta > 0) Changed++;
            if (delta > 1) Above++;
            if (delta <= Max) return;
            Max = delta;
            X = x;
            Y = y;
        }
    }

    internal static void Compare(string wpf, string capture, string output, byte[] diff, int width, int height)
    {
        var scene = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(wpf, "scene.json")));
        var reference = scene.GetProperty("frames")[0];
        var bounds = reference.GetProperty("bounds").EnumerateArray().ToDictionary(b => b.GetProperty("Name").GetString()!);
        var glyphs = JsonSerializer.Deserialize<GlyphSample[]>(File.ReadAllText(Path.Combine(capture, "glyphs.json")))!;
        var rows = new List<string> { "label,row,glyphs,baselineWpf,baselineActual,maxAdvanceDelta" };
        foreach (var id in new[] { "SpeakerText", "DialogueText" })
        {
            var label = bounds[id];
            string[] lines = label.GetProperty("text").GetString()!.Split('\n');
            var runs = label.GetProperty("glyphs");
            if (runs.GetArrayLength() != lines.Length) throw new InvalidDataException("Expected single-run reference lines");
            for (int i = 0; i < lines.Length; i++)
            {
                var run = runs[i];
                var actual = glyphs.First(g => g.row == i && g.input == lines[i]);
                var advances = run.GetProperty("advances").Deserialize<double[]>()!;
                double baseline = run.GetProperty("baseline")[1].GetDouble();
                if (actual.file != run.GetProperty("font").GetString() || actual.size != run.GetProperty("size").GetDouble() ||
                    actual.weight != run.GetProperty("weight").GetInt32() || actual.advances.Length != advances.Length ||
                    actual.glyphs.Length != advances.Length) throw new InvalidDataException("Font or cluster mismatch");
                double error = advances.Zip(actual.advances, (a, b) => Math.Abs(a - b)).Max();
                if (Math.Abs(baseline - actual.baseline) > .01 || error > .03) throw new InvalidDataException("Line metrics");
                rows.Add(FormattableString.Invariant($"{id},{i},{advances.Length},{baseline:F5},{actual.baseline:F5},{error:F5}"));
            }
        }
        File.WriteAllLines(Path.Combine(output, "metrics.csv"), rows);

        Areas(reference, Path.Combine(output, "areas.csv"), diff, width, height);
    }

    // Use the bounds of the filtered frame, not the opening dialogue.
    // These measurements include the effect and the final resampling.
    internal static void Filtered(string scenePath, string name, string output, byte[] diff, int width, int height)
    {
        var scene = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(scenePath));
        var reference = scene.GetProperty("frames").EnumerateArray().Single(f => f.GetProperty("name").GetString() == name);
        Areas(reference, output, diff, width, height);
    }

    private static void Areas(JsonElement reference, string file, byte[] diff, int width, int height)
    {
        var stage = reference.GetProperty("stageInClient").Deserialize<double[]>()!;
        var projection = new Projection(stage[0], stage[1], (stage[2] - stage[0]) / 1280, (stage[3] - stage[1]) / 720);
        var bounds = reference.GetProperty("bounds").EnumerateArray().ToDictionary(b => b.GetProperty("Name").GetString()!);
        var names = new[] { "SpeakerText", "DialogueText", "PauseButton", "DialogueFooter", "DialoguePanel", "Background" };
        var areas = names.Select(_ => new Area()).ToArray();
        var boxes = names.SkipLast(1).Select(name =>
        {
            var b = bounds[name];
            return projection.Scissor(new(b.GetProperty("x").GetDouble(), b.GetProperty("y").GetDouble(),
                b.GetProperty("width").GetDouble(), b.GetProperty("height").GetDouble()), width, height);
        }).ToArray();
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = 0;
                foreach (var b in boxes)
                {
                    if (x >= b.X && y >= b.Y && x < b.X + b.Width && y < b.Y + b.Height) break;
                    i++;
                }
                areas[i].Add(x, y, diff[4 * (y * width + x)]);
            }
        var stats = new List<string> { "region,pixels,different,above1,percentAbove1,max,firstX,firstY" };
        for (int i = 0; i < names.Length; i++)
        {
            var a = areas[i];
            if (a.Pixels == 0) throw new InvalidDataException("Empty region " + names[i]);
            stats.Add(FormattableString.Invariant($"{names[i]},{a.Pixels},{a.Changed},{a.Above},{100d * a.Above / a.Pixels:F4},{a.Max},{a.X},{a.Y}"));
        }
        File.WriteAllLines(file, stats);
    }
}
