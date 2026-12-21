// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;
using Xunit.Sdk;

namespace KNE.Tests.Phase3;

internal sealed class SessionTrace(string route, string root)
{
    internal static readonly string DirectoryPath = Locate();
    private readonly JsonArray turns = [];
    private int? randomSeed;

    private static string Locate()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "KNE.Tests.csproj")))
                return Path.Combine(dir.FullName, "Phase3");
        throw new DirectoryNotFoundException("Phase3");
    }

    internal void Record(string action, JsonNode? observation)
    {
        Normalize(observation);
        turns.Add(new JsonObject { ["Step"] = turns.Count + 1, ["Action"] = action, ["Observation"] = observation });
    }

    private void Normalize(JsonNode? node)
    {
        if (node is JsonArray array)
        {
            foreach (var child in array) Normalize(child);
            return;
        }
        if (node is not JsonObject obj) return;
        if (obj.ContainsKey("ProjectPath"))
        {
            Assert.Equal(root, obj["ProjectPath"]!.GetValue<string>());
            obj["ProjectPath"] = "$PROJECT";
            // B has a recorded seed. Other processes choose a fresh random seed on
            // launch. Check that it stays constant for the entire worker lifetime.
            int seed = obj["Seed"]!.GetValue<int>();
            if (route.StartsWith('B')) Assert.Equal(1729, seed);
            else
            {
                Assert.InRange(seed, 1, int.MaxValue - 1);
                Assert.Equal(randomSeed ??= seed, seed);
                obj["Seed"] = "$RANDOM";
            }
        }
        if (obj["LogicMilliseconds"] != null && obj.ContainsKey("Story"))
        {
            Assert.True(obj["LogicMilliseconds"]!.GetValue<double>() >= 0);
            obj["LogicMilliseconds"] = 0;
        }
        foreach (var (key, value) in obj.ToArray())
        {
            if (value is JsonValue scalar && scalar.TryGetValue<string>(out string? path) &&
                path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                obj[key] = "$PROJECT/" + Path.GetRelativePath(root, path).Replace('\\', '/');
            else Normalize(value);
        }
    }

    internal void NewWorker() => randomSeed = null;

    internal void Verify()
    {
        string name = route + ".json";
        // Capture is opt-in and cannot overwrite a checked-in expectation.
        if (Environment.GetEnvironmentVariable("KNE_PHASE3_CAPTURE") is { Length: > 0 } output)
        {
            var options = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            using var file = new FileStream(Path.Combine(output, name), FileMode.CreateNew);
            using var writer = new StreamWriter(file) { NewLine = "\n" };
            writer.WriteLine("[");
            for (int i = 0; i < turns.Count; i++)
                writer.WriteLine(turns[i]!.ToJsonString(options) + (i + 1 == turns.Count ? "" : ","));
            writer.WriteLine("]");
            return;
        }

        // Both public implementations must match a single independent expectation.
        if (route is "B-local" or "B-client") name = "B-public.json";
        var expected = JsonNode.Parse(File.ReadAllText(Path.Combine(DirectoryPath, "Baseline", name)))!.AsArray();
        CompareTurns(route, expected, turns);
    }

    internal static void CompareTurns(string name, JsonArray expected, JsonArray actual)
    {
        for (int i = 0; i < Math.Min(expected.Count, actual.Count); i++)
            Compare(expected[i], actual[i], $"{name} #{i + 1} {expected[i]!["Action"]}");
        if (expected.Count != actual.Count)
            throw new XunitException($"{name} #{Math.Min(expected.Count, actual.Count) + 1}: {expected.Count} != {actual.Count} steps");
    }

    // Report the first changed leaf including missing keys. JSON null and an absent
    // property differ on the wire, while object member order has no meaning.
    internal static void Compare(JsonNode? expected, JsonNode? actual, string path)
    {
        if (expected is JsonObject a && actual is JsonObject b)
        {
            foreach (var (key, value) in a)
            {
                if (!b.TryGetPropertyValue(key, out var item)) throw new XunitException($"{path}.{key} missing");
                Compare(value, item, path + "." + key);
            }
            foreach (var (key, _) in b)
                if (!a.ContainsKey(key)) throw new XunitException($"{path}.{key} unexpected");
        }
        else if (expected is JsonArray left && actual is JsonArray right)
        {
            for (int i = 0; i < Math.Min(left.Count, right.Count); i++)
                Compare(left[i], right[i], $"{path}[{i}]");
            if (left.Count != right.Count) throw new XunitException($"{path}.Count {left.Count} != {right.Count}");
        }
        else if (!JsonNode.DeepEquals(expected, actual))
            throw new XunitException($"{path} expected {expected?.ToJsonString() ?? "null"}, got {actual?.ToJsonString() ?? "null"}");
    }
}
