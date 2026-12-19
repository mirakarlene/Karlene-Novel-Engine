// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text.Json;
using KNE.Tests.Compatibility;
using Xunit;

namespace KNE.Tests.Phase2;

public sealed class ScriptCompilerTests
{
    [Theory]
    [InlineData("commands")]
    [InlineData("timed")]
    [InlineData("plugin")]
    [InlineData("legacy")]
    public void PortableCompilerMatchesHostAndLegacyMarkers(string name)
    {
        string source = GraphBaselineTests.Input(name + ".knegraph");
        var graph = GraphDocument.Parse(source);
        string before = graph.Serialize();
        var host = VisualScript.Parse(source);
        var compiler = new ScriptCompiler();
        foreach (bool preview in new[] { false, true })
        foreach (bool subsystem in new[] { false, true })
        {
            var result = compiler.Compile(graph, preview, subsystem);
            Assert.Equal(host.Compile(preview, subsystem), result.Source);
            CheckLines(result, graph.Nodes.Count(n => n.Kind != ScriptNodeKind.Initialization));
        }
        Assert.Equal(before, graph.Serialize());
    }

    [Fact]
    public void DetachedShaderInvocationKeepsItsFlowPortBeforeAnySerialization()
    {
        var scene = VisualScript.Create();
        var node = BlockLibrary.Create(ScriptNodeKind.ShaderContainer);
        node.Id = "effect";
        node.Path = "game/shaders/effect.kneshader";
        node.Next = "end";
        scene.Nodes[0].Next = node.Id;
        scene.Nodes[1] = node;

        var draft = scene.CaptureDraft();
        Assert.Equal("end", Assert.Single(draft.Nodes[1].Outputs()).Target);
        var result = scene.CompileScene();
        Assert.Contains("apply_shader(", result.Source);
        Assert.Equal(new ScriptCompiler().Compile(draft).Source, result.Source);
        CheckLines(result, 3);
    }

    [Fact]
    public void WhileUsesLastMarkerAndEscapedIdsRoundTrip()
    {
        const string id = "слово\n\"\\\u0001\u0085";
        var graph = new GraphDocument { Nodes =
        [
            new() { Kind = ScriptNodeKind.Start, Id = "start", Next = id },
            new() { Kind = ScriptNodeKind.While, Id = id, Variable = "score", Value = "1",
                ValueKind = ScriptValueKind.Number, True = "body", Next = "end" },
            new() { Kind = ScriptNodeKind.Dialogue, Id = "body", Text = "kne_runtime_node(\\\"fake\\\")", Next = "end" },
            new() { Kind = ScriptNodeKind.End, Id = "end", EndAction = ScriptEndAction.Menu }
        ] };
        foreach (bool preview in new[] { false, true })
        foreach (bool subsystem in new[] { false, true })
        {
            var result = new ScriptCompiler().Compile(graph, preview, subsystem);
            CheckLines(result, 4);
            var markers = result.Source.Split('\n').Select((s, i) => (s, i))
                .Where(row => row.s.Contains("kne_runtime_node(" + LuaLiteral.Quote(id) + ")")).ToArray();
            Assert.Equal(2, markers.Length);
            Assert.Equal(markers[1].i + 1, result.NodeLines[id]);
            Assert.Equal(preview, result.Source.Contains("kne_editor_node("));
            Assert.Equal(!subsystem, result.Source.Contains("kne_end("));
        }
    }

    [Fact]
    public async Task ControlProjectUsesSeparateLineMapsForStepMode()
    {
        using var copy = new CompatibilityProject("D");
        var scripts = GameScripts.Load(await copy.LoadAsync());
        var scene = Assert.Single(scripts.Files, file => file.Graph != null);
        foreach (bool preview in new[] { false, true })
        {
            var result = scene.Graph!.CompileScene(preview);
            var code = scripts.GraphCode(scene, preview);
            Assert.Equal(scripts.GraphSource(scene, preview), result.Source);
            Assert.Same(code.Lines, scripts.GraphCode(scene, preview).Lines);
            Assert.Equal(result.NodeLines.OrderBy(p => p.Key), code.Lines!.OrderBy(p => p.Key));
            CheckLines(result, scene.Graph.Nodes.Count(n => n.Kind != ScriptNodeKind.Initialization));
        }
    }

    private static void CheckLines(ScriptCompilation result, int expected)
    {
        // Keep the historical token reader as an independent oracle for cached and exported Lua.
        Assert.Equal(expected, result.NodeLines.Count);
        Assert.Equal(FrameCatalog.GraphLines(result.Source).OrderBy(p => p.Key), result.NodeLines.OrderBy(p => p.Key));
    }

    [Fact]
    public void RejectsWrongDocumentKindsAndReportsTheBrokenNode()
    {
        var compiler = new ScriptCompiler();
        Assert.Throws<InvalidDataException>(() => compiler.Compile(new() { IsShader = true }));
        Assert.Throws<InvalidDataException>(() => compiler.Compile(new() { IsVisualLua = true }));
        var scene = VisualScript.Create();
        scene.Nodes[1].Next = "missing";
        string before = scene.Serialize();
        Assert.Contains("(dialogue)", Assert.Throws<InvalidDataException>(() => compiler.Compile(scene.ToGraphDocument())).Message);
        Assert.Contains("«Реплика» (dialogue)", Assert.Throws<InvalidDataException>(() => scene.Compile()).Message);
        Assert.Equal(before, scene.Serialize());
    }

    [Fact]
    public void MovedContractsResolveThroughTheHostAndCommandJsonKeepsWireFormat()
    {
        var host = typeof(VisualScript).Assembly;
        foreach (var type in new[] { typeof(LogicCompiler), typeof(CalculationCompiler), typeof(ChoiceRequest), typeof(ChoiceRequestOption) })
        {
            Assert.Same(type, host.GetType(type.FullName!, throwOnError: true));
            Assert.Contains(type, host.GetForwardedTypes());
        }
        var scene = VisualScript.Create();
        var node = scene.Nodes[1];
        node.Kind = ScriptNodeKind.RegisterCharacter;
        node.Character = new() { Id = "ada", Name = "Ada" };
        Assert.Contains(LuaLiteral.Quote(JsonSerializer.Serialize(node.Character, EngineSettings.JsonOptions)), scene.Compile());
    }
}
