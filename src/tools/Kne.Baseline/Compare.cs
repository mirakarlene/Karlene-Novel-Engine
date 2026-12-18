// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#:property PublishAot=false
using System.Globalization;

// Run with dotnet run --file Compare.cs -- <before> <after> <A/A reference> <output.tsv>
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length != 4) throw new ArgumentException("Expected: before after reference output.tsv");
static IEnumerable<string[]> Rows(string folder, string file) =>
    File.ReadLines(Path.Combine(folder, file + ".tsv")).Skip(1).Select(line => line.Split('\t'));

static Dictionary<string, string> Inputs(string folder) =>
    Rows(folder, "runs").ToDictionary(r => r[0], r => string.Join('\t', r[1], r[5], r[6], r[7], r[8], r[9], r[10]));

static double Median(IEnumerable<double> values)
{
    var a = values.Order().ToArray();
    return (a[(a.Length - 1) / 2] + a[a.Length / 2]) / 2;
}

// Keep the round as a join key even when one side lacks a WDDM counter.
// Collapsing repeated requests inside each run prevents weighting a slow run twice.
static Dictionary<string, Dictionary<string, double>> Measurements(string folder) =>
    Rows(folder, "samples").GroupBy(row =>
    {
        var run = row[0].Split('-');
        return string.Join('\t', run[0], run[1], run[3], row[2], row[3], row[4]);
    }).ToDictionary(g => g.Key, g => g.GroupBy(r => r[0]).ToDictionary(x => x.Key, x => Median(x.Select(r => double.Parse(r[5])))));

var a = Inputs(args[0]);
var b = Inputs(args[1]);
var baseline = Inputs(args[2]);
if (a.Count == 0 || !a.OrderBy(p => p.Key).SequenceEqual(b.OrderBy(p => p.Key)))
    throw new InvalidDataException("Mismatched runs, inputs, API, output, size or DPI.");
if (a.Any(p => baseline.GetValueOrDefault(p.Key) != p.Value))
    throw new InvalidDataException("A/A reference conditions differ.");
var before = Measurements(args[0]);
var after = Measurements(args[1]);
var reference = Measurements(args[2]);
using var output = new StreamWriter(File.Open(args[3], FileMode.CreateNew));
output.WriteLine("fixture\trole\tcache\tphase\tmetric\tunit\tpairs\tbefore\tafter\tmedianDelta\tminDelta\tmaxDelta\tspanAA\thigher\tlower\toutsideAA");
foreach (string key in before.Keys.Union(after.Keys).Order(StringComparer.Ordinal))
{
    var left = before.GetValueOrDefault(key) ?? [];
    var right = after.GetValueOrDefault(key) ?? [];
    var ids = left.Keys.Intersect(right.Keys).ToArray();
    if (ids.Length == 0)
    {
        Console.WriteLine($"No matched samples for {key}");
        continue;
    }
    var deltas = ids.Select(id => right[id] - left[id]).ToArray();
    var delta = Median(deltas);
    var aa = reference.GetValueOrDefault(key);
    double? span = aa?.Count >= 5 ? aa.Values.Max() - aa.Values.Min() : null;
    // A flag denotes magnitude only. A positive delta is desirable for FPS and
    // undesirable for latency. The operator must interpret the actual metric.
    string flag = span == null || ids.Length < 5 ? "unknown" :
        Math.Abs(delta) > span + 1e-6 ? "yes" : "no";
    output.WriteLine($"{key}\t{ids.Length}\t{Median(ids.Select(id => left[id])):F6}\t{Median(ids.Select(id => right[id])):F6}\t{delta:F6}\t{deltas.Min():F6}\t{deltas.Max():F6}\t{span:F6}\t{deltas.Count(d => d > 0)}\t{deltas.Count(d => d < 0)}\t{flag}");
}
Console.WriteLine($"Matched {a.Count} launches per revision.");
