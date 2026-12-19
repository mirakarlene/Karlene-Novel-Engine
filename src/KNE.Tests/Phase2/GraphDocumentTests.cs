// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using KNE.Tests.Compatibility;
using Xunit;
using static KNE.Tests.Phase2.GraphBaselineTests;

namespace KNE.Tests.Phase2;

public sealed class GraphDocumentTests
{
    [Theory]
    [InlineData("legacy.knegraph")]
    [InlineData("timed.knegraph")]
    [InlineData("plugin.knegraph")]
    [InlineData("commands.knegraph")]
    [InlineData("draft.knegraph")]
    [InlineData("animated.kneshader")]
    [InlineData("nested.kneshader")]
    [InlineData("source.vlua")]
    public async Task DraftRoundTripsThroughPortableModelAndEditor(string file)
    {
        using var project = new CompatibilityProject("A");
        var path = Path.Combine(project.Root, file);
        var original = file == "source.vlua" ? VisualLua.ParseSource(Input("source.lua")).Serialize() : Input(file);
        await File.WriteAllTextAsync(path, original);
        var document = await ScriptDocument.OpenAsync(project.Root, path);
        var expected = document.Graph!.Serialize();
        var portable = GraphDocument.Parse(original);
        Assert.Equal(expected, portable.Serialize());
        document.Graph = VisualScript.FromGraphDocument(portable);
        Assert.False(document.IsDirty);
        Assert.Equal(expected, JsonSerializer.Serialize(document.Graph, VisualScript.JsonOptions));
        Assert.Equal(expected, document.Graph.ToGraphDocument().Serialize());
        Assert.Equal(expected, JsonSerializer.Deserialize<VisualScript>(expected, VisualScript.JsonOptions)!.Serialize());

        document.Graph.Nodes[0].X += 37;
        Assert.True(document.IsDirty);
        Assert.Equal(original, await File.ReadAllTextAsync(path));
        Assert.Equal(expected, portable.Serialize());
        var edited = document.Graph.ToGraphDocument().Serialize();
        await document.SaveAsync();
        Assert.False(document.IsDirty);
        var reopened = await ScriptDocument.OpenAsync(project.Root, path);
        Assert.False(reopened.IsDirty);
        Assert.Equal(edited, reopened.Graph!.Serialize());
        if (file == "draft.knegraph") Assert.Throws<InvalidDataException>(() => reopened.Graph.Compile());
    }

    [Fact]
    public void AllBuiltInSettingsHavePortableJsonAndIndependentHostCopies()
    {
        foreach (var entry in BlockLibrary.Definitions)
        {
            var node = BlockLibrary.Create(entry);
            var document = new VisualScript { IsShader = ShaderLibrary.IsShader(node.Kind), Nodes = [node] };
            var portable = document.CaptureDraft();
            string json = JsonSerializer.Serialize(document, VisualScript.JsonOptions);
            Assert.Equal(json, JsonSerializer.Serialize(portable, GraphDocument.JsonOptions));
            // Some defaults are draft-only (for example an unset variable). The structural
            // outcome of a snapshot must match opening that same JSON in the old host.
            var expected = Record.Exception(() => VisualScript.Parse(json));
            var actual = Record.Exception(() => VisualScript.FromGraphDocument(portable));
            Assert.Equal(expected?.Message, actual?.Message);
        }
    }

    [Fact]
    public void SnapshotOwnsNestedMutableDataInBothDirections()
    {
        var host = VisualScript.Parse(Input("plugin.knegraph"));
        var node = host.Nodes[1];
        node.Plugin!.Parameters["nested"] = new JsonArray(1, 2, 3);
        node.Logic = new();
        node.Calculation = new();
        node.Shader = new();
        node.Shader.Inputs["UV"] = new("source");
        node.SystemArguments = new() { ["value"] = new("number", "1") };
        node.Character = new() { NameColor = "AliceBlue" };
        var portable = host.ToGraphDocument();
        Assert.IsType<CharacterData>(portable.Nodes[1].Character);
        var copy = VisualScript.FromGraphDocument(portable);
        string before = host.Serialize();
        var changed = portable.Nodes[1];
        changed.Plugin!.Inputs[0] = "changed";
        changed.Plugin.Parameters["nested"]![0] = 9;
        changed.Options[0].Text = "changed";
        changed.Logic!.Condition.Children[0].Operator = "not";
        changed.Calculation!.Steps.Clear();
        changed.Calculation.Weights.Clear();
        changed.Shader!.Inputs.Clear();
        changed.Shader.Values["x"] = 1;
        changed.SystemArguments!.Clear();
        portable.Nodes[0].TargetInputs!.Clear();
        Assert.NotEqual(before, portable.Serialize());
        Assert.Equal(before, host.Serialize());
        Assert.Equal(before, copy.Serialize());
    }

    [Fact]
    public void NormalizationIsReadOnlyAndCommentsRedirectOrderedPorts()
    {
        var source = """
            {"Nodes":[
                {"Id":"old","Kind":"Condition","True":"note","False":"stop","TargetInputs":{"0":1,"1":2}},
                {"Id":"note","Kind":"Comment","Next":"go"},
                {"Id":"go","Kind":"GotoScene","Category":"narrative"},
                {"Id":"stop","Kind":"ConsoleWrite","Category":"narrative"}]}
            """;
        var graph = GraphDocument.Parse(source);
        Assert.Equal(ScriptNodeKind.Branching, graph.Nodes[0].Kind);
        Assert.Equal("go", graph.Nodes[0].True);
        Assert.Equal("stop", graph.Nodes[0].False);
        Assert.Equal(0, graph.Nodes[0].TargetInput(0));
        Assert.Equal(2, graph.Nodes[0].TargetInput(1));
        Assert.Null(graph.Nodes[1].Next);
        Assert.Equal("flows", graph.Nodes[2].Category);
        Assert.Equal("meta_system", graph.Nodes[3].Category);
        graph.Nodes[0].Kind = ScriptNodeKind.Condition;
        graph.Serialize();
        Assert.Equal(ScriptNodeKind.Condition, graph.Nodes[0].Kind);
        Assert.Same(GraphDocument.JsonOptions, VisualScript.JsonOptions);
    }

    [Fact]
    public void HostChecksRunInTheOriginalOrder()
    {
        var graph = VisualScript.Create();
        var node = graph.Nodes[1];
        node.Character = new() { NameColor = "not-a-wpf-color" };
        node.Kind = ScriptNodeKind.Arithmetic;
        node.Calculation = new() { A = "1+" };
        graph.Nodes[2].Id = node.Id;
        Assert.Contains("цвет текста", Assert.Throws<InvalidDataException>(() => graph.Serialize()).Message);
        node.Character = null;
        Assert.Contains("Числовое выражение", Assert.Throws<InvalidDataException>(() => graph.Serialize()).Message);
        node.Calculation = new();
        Assert.Contains("уникальный", Assert.Throws<InvalidDataException>(() => graph.Serialize()).Message);
    }

    [Theory]
    [InlineData("{\"version\":1}")]
    [InlineData("{\"Version\":2}")]
    [InlineData("{\"IsShader\":true,\"IsVisualLua\":true}")]
    [InlineData("{\"Nodes\":[{\"Unknown\":1}]}")]
    [InlineData("{\"Nodes\":[{\"Kind\":\"Arithmetic\",\"Calculation\":{\"A\":\"(2+\"}}]}")]
    [InlineData("{\"Nodes\":[{\"Kind\":\"CompoundCondition\",\"Logic\":{\"Condition\":{\"Operator\":\"or\",\"Children\":[]}}}]}")]
    [InlineData("{\"Nodes\":[{\"Id\":\"a\",\"Kind\":\"Start\",\"Next\":\"b\"},{\"Id\":\"b\",\"Kind\":\"Comment\",\"Next\":\"b\"}]}")]
    public void StrictReadersRejectMalformedDocuments(string json)
    {
        Assert.Throws<InvalidDataException>(() => GraphDocument.Parse(json));
        Assert.Throws<InvalidDataException>(() => VisualScript.Parse(json));
    }
}
