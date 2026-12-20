// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using Xunit;

namespace KNE.Tests.Phase2;

public sealed class VisualLuaCompilerTests
{
    [Theory]
    [InlineData("")]
    [InlineData("-- only\r\n--[[tail]]")]
    [InlineData("if x then\r\n f() -- before else\r\nelse g() -- before end\nend\n-- tail")]
    [InlineData("if a then f() elseif b then g() else h() end\nreturn '--'\r\n")]
    public void PortableGraphPreservesFragmentsAndCommentPositions(string source)
    {
        var graph = VisualLuaCompiler.ParseSource(source);
        Assert.True(graph.IsVisualLua);
        var saved = graph.Serialize();
        var copy = GraphDocument.Parse(saved);
        Assert.Equal(source, VisualLuaCompiler.Compile(copy));
        Assert.Equal(source, VisualScript.Parse(saved).Compile());
        Assert.Equal(saved, copy.Serialize());
    }

    [Fact]
    public void IncompleteAndOversizedChunksRemainEditable()
    {
        foreach (var source in new[] { "local x = {", string.Concat(Enumerable.Repeat("f()\n", GraphDocumentData.DefaultBlockLimit)) })
        {
            var graph = VisualLuaCompiler.ParseSource(source);
            var raw = Assert.Single(graph.Nodes, n => n.Lua != null);
            Assert.Equal("raw", raw.Lua!.Operation);
            Assert.Equal(source, VisualLuaCompiler.Compile(graph));
            raw.Lua = raw.Lua with { Code = "return 42" };
            Assert.Equal("return 42", VisualLuaCompiler.Compile(graph));
        }
    }

    [Fact]
    public void LineMapAccountsForInsertedLabelsAndEditedComments()
    {
        var graph = VisualLuaCompiler.ParseSource("-- note\r\nwhile x do\n f()\nend\r\nreturn 1");
        graph.Nodes.Single(n => n.Kind == ScriptNodeKind.Comment).Text = "first\nsecond";
        var loop = graph.Nodes.Single(n => n.Lua?.Operation == "while");
        var spec = LuaCommands.Blocks["continue"];
        var next = new GraphNode { Kind = ScriptNodeKind.LuaBlock, Category = spec.Category,
            Lua = spec.CreateSettings(), Next = loop.True };
        graph.Nodes.Add(next);
        loop.True = next.Id;
        var lines = new Dictionary<string, int>();
        var lua = VisualLuaCompiler.Compile(graph, lines);
        Assert.Equal(lua, VisualLuaCompiler.Compile(graph));
        var output = lua.Split('\n');
        Assert.Contains("while x", output[lines[loop.Id] - 1]);
        Assert.Contains("f()", output[lines[next.Next!] - 1]);
        Assert.Contains("return 1", output[lines[loop.Next!] - 1]);
        Assert.DoesNotContain("start", lines.Keys);
    }

    [Fact]
    public void RejectsWrongDocumentAndDetachedBlocks()
    {
        Assert.Throws<InvalidDataException>(() => VisualLuaCompiler.Compile(new GraphDocument()));
        var graph = VisualLuaCompiler.ParseSource("f()");
        graph.Nodes.Single(n => n.Kind == ScriptNodeKind.Start).Next = null;
        Assert.Throws<InvalidDataException>(() => VisualLuaCompiler.Compile(graph));
    }
}
