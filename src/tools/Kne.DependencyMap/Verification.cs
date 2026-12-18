// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Kne.DependencyMap;

internal static class Verification
{
    internal static void CheckCycles()
    {
        // The bridge b -> c must not merge the two components. e and the isolated self-loop stay out.
        (string, string)[] edges = [("a", "b"), ("b", "a"), ("b", "c"), ("c", "d"), ("d", "c"),
            ("e", "b"), ("f", "f"), ("g", "h"), ("h", "i"), ("i", "g")];
        foreach (var graph in new[] { edges, edges.Reverse().ToArray() })
        {
            var cycles = Report.Components(graph);
            if (cycles.Count != 7 || cycles["a"] != "a" || cycles["b"] != "a" || cycles["c"] != "c" ||
                cycles["d"] != "c" || cycles["g"] != "g" || cycles["h"] != "g" || cycles["i"] != "g")
                throw new InvalidDataException("Incorrect strongly connected components");
        }
        Console.WriteLine("Cycle checks passed.");
    }

    internal static void CheckBaseline(string output)
    {
        CheckCycles();
        var baseline = Path.GetFullPath("../docs/architecture/baseline");
        // Compare records after line-ending normalization so Windows checkouts can use core.autocrlf.
        // index.tsv also pins the detailed list of internal uses which stays in the local report.
        var files = Directory.GetFiles(output, "*.tsv").Select(Path.GetFileName)
            .Where(name => name != "internal.tsv").ToHashSet(StringComparer.Ordinal);
        if (!files.Contains("index.tsv") || !files.SetEquals(Directory.GetFiles(baseline, "*.tsv").Select(Path.GetFileName)))
            throw new InvalidDataException("Unexpected set of report tables");
        foreach (string name in files.Cast<string>())
        {
            if (!File.ReadLines(Path.Combine(baseline, name)).SequenceEqual(File.ReadLines(Path.Combine(output, name))))
                throw new InvalidDataException($"Snapshot changed: {name}. Review {output}");
        }
        Console.WriteLine("Dependency snapshot matches the baseline.");
    }
}
