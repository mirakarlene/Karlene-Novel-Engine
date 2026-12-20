// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using KNE.Tests.Compatibility;
using Xunit;
using static KNE.Tests.Phase2.GraphBaselineTests;

namespace KNE.Tests.Phase2;

public sealed class ShaderCompilerTests
{
    [Fact]
    public void DefaultGraphMatchesOriginalHostFactory()
    {
        var texture = ScriptNodeFactory.Create(ScriptNodeKind.ShaderTexture);
        texture.Id = "texture"; texture.X = 60; texture.Y = 80;
        var output = ScriptNodeFactory.Create(ScriptNodeKind.ShaderOutput);
        output.Id = "output"; output.X = 430; output.Y = 80;
        output.Shader!.Inputs["Color"] = new(texture.Id);
        var original = new VisualScript { IsShader = true, FunctionName = "shader", Nodes = [texture, output] };
        Assert.Equal(original.Serialize(), ShaderGraphCompiler.Create().Serialize());
        Assert.Equal(original.Serialize(), VisualScript.FromGraphDocument(ShaderCompiler.Create()).Serialize());
        Assert.True(ShaderCompiler.Compile(ShaderCompiler.Create()).IsIdentity);
    }

    [Theory]
    [InlineData("animated")]
    [InlineData("identity")]
    [InlineData("nested")]
    public void PortableGraphMatchesFrozenSourceAndHostMetadata(string name)
    {
        using var copy = new CompatibilityProject("C");
        string key = $"game/{name}.kneshader";
        var graph = GraphDocument.Parse(Input(name + ".kneshader"));
        var result = ShaderCompiler.Compile(graph, key, node =>
        {
            Assert.Equal("game/negative.kneshader", node.Path);
            return new(node.Path, () => GraphDocument.Parse(File.ReadAllText(Path.Combine(copy.Root, node.Path))));
        });
        var host = ShaderGraphCompiler.Compile(VisualScript.Parse(Input(name + ".kneshader")), copy.Root, Path.Combine(copy.Root, key));
        Assert.Equal(File.ReadAllText(Path.Combine(DirectoryPath, "Expected", name + ".glsl")), result.Glsl);
        Assert.Equal(host.Glsl, result.Glsl);
        Assert.Equal((host.Target, host.Screen, host.Animated, host.IsIdentity, host.ActivationScript),
            (result.Target, result.Screen, result.Animated, result.IsIdentity, result.ActivationScript));
        Assert.Equal(host.Parameters.Count, result.Parameters.Count);
        foreach (var (a, b) in host.Parameters.Zip(result.Parameters))
        {
            Assert.Equal((a.Id, a.Name, a.Kind, a.Minimum, a.Maximum), (b.Id, b.Name, b.Kind, b.Minimum, b.Maximum));
            Assert.Equal(a.Values, b.Values);
        }
    }

    [Fact]
    public void IncludesShareCanonicalKeyButKeepOriginalParameterIdsAndActivationOrder()
    {
        var parent = GraphDocument.Parse(Input("nested.kneshader"));
        parent.Nodes[1].Path = "game/NEGATIVE.kneshader";
        var child = GraphDocument.Parse(Input("animated.kneshader"));
        var before = child.Serialize();
        var values = new Dictionary<string, double[]> { ["game/negative.kneshader::gain"] = [.25] };
        ShaderInclude Resolve(GraphNodeData _) => new("game/negative.kneshader", () => child);
        var result = ShaderCompiler.Compile(parent, resolve: Resolve, exposed: values);
        Assert.True(result.Animated);
        Assert.Collection(result.Parameters,
            a => { Assert.Equal("game/negative.kneshader::gain", a.Id); Assert.Equal(.25, Assert.Single(a.Values)); },
            b => { Assert.Equal("game/NEGATIVE.kneshader::gain", b.Id); Assert.Equal(1d, Assert.Single(b.Values)); });
        const string activate = "include_lua(\"game/scripts/gamelogic.lua\")\r\n";
        Assert.Equal(activate + activate, result.ActivationScript);
        Assert.Equal(before, child.Serialize());
        values["game/negative.kneshader::gain"] = [double.NaN];
        Assert.Contains("gain", Assert.Throws<InvalidDataException>(() =>
            ShaderCompiler.Compile(parent, resolve: Resolve, exposed: values)).Message);
    }

    [Fact]
    public void CycleIsRejectedBeforeReopeningRootAndDetachedBlocksAreStillChecked()
    {
        var graph = GraphDocument.Parse(Input("nested.kneshader"));
        Assert.Contains("inner", Assert.Throws<InvalidDataException>(() => ShaderCompiler.Compile(graph)).Message);
        var error = Assert.Throws<InvalidDataException>(() => ShaderCompiler.Compile(graph, "game/root.kneshader",
            _ => new("GAME/Root.kneshader", () => throw new InvalidOperationException("Reopened root"))));
        Assert.Contains("циклическое", error.Message);
        var loop = GraphDocument.Parse(Input("loop.kneshader"));
        loop.Nodes.Single(n => n.Kind == ScriptNodeKind.ShaderOutput).Shader!.Inputs.Clear();
        Assert.Contains("negative", Assert.Throws<InvalidDataException>(() => ShaderCompiler.Compile(loop)).Message);
    }

    [Fact]
    public void HostRejectsDirectoryInPlaceOfAnInclude()
    {
        using var copy = new CompatibilityProject("C");
        var graph = VisualScript.Parse(Input("nested.kneshader"));
        graph.Nodes[0].Path = "folder.kneshader";
        Directory.CreateDirectory(Path.Combine(copy.Root, graph.Nodes[0].Path));
        Assert.ThrowsAny<IOException>(() => ShaderGraphCompiler.Compile(graph, copy.Root));
    }
}
