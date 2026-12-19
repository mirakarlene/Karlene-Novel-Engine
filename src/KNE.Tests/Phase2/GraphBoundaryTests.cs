// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text;
using KNE.Tests.Compatibility;
using Xunit;
using static KNE.Tests.Phase2.GraphBaselineTests;

namespace KNE.Tests.Phase2;

public sealed class GraphBoundaryTests
{
    internal static VisualScript Chain(int count)
    {
        var graph = VisualScript.Create();
        graph.Nodes.RemoveRange(1, 2);
        for (int i = 0; i < count - 2; i++)
        {
            string id = "line" + i;
            graph.Nodes[^1].Next = id;
            graph.Nodes.Add(new() { Id = id, Kind = ScriptNodeKind.Dialogue, Text = id });
        }
        graph.Nodes[^1].Next = "end";
        graph.Nodes.Add(new() { Id = "end", Kind = ScriptNodeKind.End });
        return graph;
    }

    [Theory]
    [InlineData("scene", 1000)]
    [InlineData("lua", 500)]
    [InlineData("shader", 500)]
    public void BlockCapacity(string mode, int limit)
    {
        VisualScript graph = mode switch
        {
            "lua" => new() { IsVisualLua = true },
            "shader" => ShaderGraphCompiler.Create(),
            _ => Chain(limit)
        };
        // Isolate storage capacity from flow validation. Unconnected nodes are valid in a draft.
        void Add() => graph.Nodes.Add(mode == "shader"
            ? new() { Kind = ScriptNodeKind.ShaderFloat, Id = $"f{graph.Nodes.Count}", Shader = new() }
            : new() { Kind = ScriptNodeKind.Start, Id = $"s{graph.Nodes.Count}" });
        while (graph.Nodes.Count < limit) Add();
        Assert.Equal(limit, VisualScript.Parse(graph.Serialize()).Nodes.Count);
        Add();
        Assert.Throws<InvalidDataException>(() => graph.Serialize());
    }

    [Fact]
    public void StructureRejectsUnknownFieldsBadCoordinatesAndDuplicateInit()
    {
        Assert.Throws<InvalidDataException>(() => VisualScript.Parse("""{"Unknown":true}"""));
        var graph = VisualScript.Parse(Input("commands.knegraph"));
        var init = graph.Nodes[0];
        foreach (int sign in new[] { -1, 1 })
        {
            init.InitPriority = sign * 10000;
            init.X = sign * 1e9;
            graph.Serialize();
            init.X += sign;
            Assert.Throws<InvalidDataException>(() => graph.Serialize());
            init.X = 0;
            init.InitPriority = sign * 10001;
            Assert.Throws<InvalidDataException>(() => graph.Serialize());
        }
        init.InitPriority = 0;
        graph.Nodes.Add(new() { Id = "second", Kind = ScriptNodeKind.Initialization });
        Assert.Throws<InvalidDataException>(() => graph.Serialize());
    }

    [Fact]
    public void ChoiceCountAndPluginInputIndexUseDifferentBounds()
    {
        var graph = VisualScript.Parse(Input("timed.knegraph"));
        var choice = graph.Nodes[1];
        while (choice.Options.Count < 20) choice.Options.Add(new() { Target = "line" });
        graph.Compile();
        choice.Options.Add(new() { Target = "line" });
        Assert.Throws<InvalidDataException>(() => graph.Serialize());

        graph = VisualScript.Parse(Input("plugin.knegraph"));
        graph.Nodes[0].TargetInputs![0] = 19;
        graph.Serialize();
        Assert.Throws<InvalidDataException>(() => graph.Compile());
        graph.Nodes[1].Plugin!.Inputs = Enumerable.Range(1, 20).Select(i => "in" + i).ToArray();
        graph.Compile();
        graph.Nodes[0].TargetInputs![0] = 20;
        Assert.Throws<InvalidDataException>(() => graph.Serialize());
    }

    [Fact]
    public async Task WrongExtensionAndConflictingEditDoNotOverwriteFiles()
    {
        using var copy = new CompatibilityProject("A");
        string path = Path.Combine(copy.Root, "scene.knegraph");
        File.WriteAllText(path, Input("identity.kneshader"));
        await Assert.ThrowsAsync<InvalidDataException>(() => ScriptDocument.OpenAsync(copy.Root, path));
        File.WriteAllText(path, Input("timed.knegraph"));
        var document = await ScriptDocument.OpenAsync(copy.Root, path);
        var choice = document.Graph!.Nodes[1];
        choice.Options.Reverse();
        Assert.True(document.IsDirty);
        Assert.Equal("empty", choice.Outputs().Last().Target);
        Assert.Empty(choice.Options.Last().Text);
        var before = File.ReadAllBytes(path);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => document.SaveAsync(new CancellationToken(true)));
        Assert.Equal(before, File.ReadAllBytes(path));
        File.WriteAllText(path, Input("draft.knegraph"));
        await Assert.ThrowsAsync<IOException>(() => document.SaveAsync());
        Assert.Equal(Input("draft.knegraph"), File.ReadAllText(path));
    }

    [Fact]
    public void ShaderOutputParameterAndTargetValidation()
    {
        using var copy = new CompatibilityProject("C");
        var graph = VisualScript.Parse(Input("animated.kneshader"));
        void Reject() => Assert.Throws<InvalidDataException>(() => ShaderGraphCompiler.Compile(graph, copy.Root));
        var gain = graph.Nodes.Single(n => n.Id == "gain").Shader!;
        gain.Values["x"] = 0;
        Assert.True(ShaderGraphCompiler.Compile(graph, copy.Root).Animated);
        gain.Values["x"] = Math.BitIncrement(1);
        Reject();
        gain.Values["x"] = 1;
        var output = graph.Nodes[^1];
        graph.Nodes.Remove(output);
        Reject();
        graph.Nodes.Add(output);
        graph.Nodes.Add(new() { Id = "extra", Kind = ScriptNodeKind.ShaderOutput, Shader = new() });
        Reject();

        graph = VisualScript.Parse(Input("identity.kneshader"));
        graph.Nodes.Add(new() { Id = "other", Kind = ScriptNodeKind.ShaderTexture, Shader = new() { Target = "sprite" } });
        Reject();
    }

    [Fact]
    public void ShaderIncludesRespectDepthTotalNodesByteLimitCyclesAndSafeMode()
    {
        using var copy = new CompatibilityProject("C");
        var graph = VisualScript.Parse(Input("nested.kneshader"));
        graph.Nodes.RemoveRange(1, 2);
        graph.Nodes[^1].Shader!.Inputs["Color"] = new("inner");
        string Child(int i) => Path.Combine(copy.Root, $"level{i}.kneshader");
        void Compile() => ShaderGraphCompiler.Compile(graph, copy.Root);
        void Reject() => Assert.Throws<InvalidDataException>(Compile);
        for (int i = 12; i >= 1; i--)
        {
            graph.Nodes[0].Path = $"level{i + 1}.kneshader";
            File.WriteAllText(Child(i), graph.Serialize());
        }
        graph.Nodes[0].Path = "level1.kneshader";
        File.WriteAllText(Child(13), Input("identity.kneshader"));
        Reject();
        File.WriteAllText(Child(12), Input("identity.kneshader"));
        Compile();
        File.WriteAllText(Child(1), graph.Serialize());
        Reject();

        // The root contributes two nodes, so the child can use 498 of its own.
        var child = VisualScript.Parse(Input("identity.kneshader"));
        for (int i = 0; i < 496; i++)
            child.Nodes.Add(new() { Kind = ScriptNodeKind.ShaderTime, Id = "t" + i, Shader = new() });
        File.WriteAllText(Child(1), child.Serialize());
        Compile();
        child.Nodes.Add(new() { Kind = ScriptNodeKind.ShaderTime, Id = "more", Shader = new() });
        File.WriteAllText(Child(1), child.Serialize());
        Reject();

        string source = Input("identity.kneshader");
        File.WriteAllText(Child(1), source + new string(' ', 2 * 1024 * 1024 - Encoding.UTF8.GetByteCount(source)));
        Compile();
        File.AppendAllText(Child(1), " ");
        Reject();

        graph.Nodes[0].Path = "../outside.kneshader";
        Assert.ThrowsAny<ArgumentException>(Compile);
        Directory.CreateDirectory(Path.Combine(copy.Root, "plugins"));
        graph.Nodes[0].Path = "plugins/test.kneshader";
        File.WriteAllText(Path.Combine(copy.Root, graph.Nodes[0].Path), source);
        var previous = Environment.GetEnvironmentVariable(EngineLaunch.PluginsEnvironment);
        try
        {
            Environment.SetEnvironmentVariable(EngineLaunch.PluginsEnvironment, "1");
            Assert.Contains("plugins", Assert.Throws<InvalidDataException>(Compile).Message);
        }
        finally { Environment.SetEnvironmentVariable(EngineLaunch.PluginsEnvironment, previous); }
    }
}
