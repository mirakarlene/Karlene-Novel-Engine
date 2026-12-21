// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using KNE.Tests.Compatibility;
using KNE.Tests.Phase3;
using Xunit;
using Xunit.Sdk;

namespace KNE.Tests.Phase4;

internal sealed class ShellTrace(string route)
{
    private readonly JsonArray events = [];
    internal static string Read(string name) => PluginTests.ReadContract("Phase4", name);
    internal static JsonArray Reference(string name) => JsonNode.Parse(Read(name + ".json"))!.AsArray();

    internal void Record(string action, object observed, int turn = 0, int generation = 1)
    {
        events.Add(JsonSerializer.SerializeToNode(new { Generation = generation, Turn = turn,
            Event = events.Count + 1, Action = action, Observed = observed }));
    }

    internal void Verify()
    {
        // Reference authoring is separate from replay. CreateNew also prevents
        // a second run from silently replacing the first observation.
        if (Environment.GetEnvironmentVariable("KNE_PHASE4_CAPTURE") is { Length: > 0 } directory)
        {
            using var file = new FileStream(Path.Combine(directory, route + ".json"), FileMode.CreateNew);
            JsonSerializer.Serialize(file, events, new JsonSerializerOptions
                { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            return;
        }
        SessionTrace.CompareTurns(route, Reference(route), events);
    }
}

public sealed class DivergenceTests
{
    [Theory]
    [InlineData("B", "choose")]
    [InlineData("E", "screen")]
    [InlineData("B", "input")]
    [InlineData("A", "start")]
    public void FirstDivergence(string name, string action)
    {
        var expected = ShellTrace.Reference(name);
        var actual = expected.DeepClone().AsArray();
        int i = actual.IndexOf(actual.First(row => (string?)row!["Action"] == action));
        switch (action)
        {
            case "choose": actual[i]!["Observed"]!["Index"] = 2; break;
            case "screen": actual.RemoveAt(i); break;
            case "input": actual[i]!["Turn"] = 0; break;
            case "start": actual.Insert(++i, actual[i - 1]!.DeepClone()); break;
        }
        var error = Assert.Throws<XunitException>(() => SessionTrace.CompareTurns(name, expected, actual));
        Assert.StartsWith($"{name} #{i + 1} ", error.Message);
    }
}
