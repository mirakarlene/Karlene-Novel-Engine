// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace KNE.Tests.Phase2;

public sealed class CommandCatalogTests
{
    internal static readonly Type[] Moved =
    [
        typeof(LogicOperand), typeof(LogicCondition), typeof(LogicSettings), typeof(WeightedNumber),
        typeof(FormulaStep), typeof(CalculationSettings), typeof(TextInputValidationMode), typeof(TextInputSettings),
        typeof(ChoiceSettings), typeof(OptionLockSettings), typeof(ChoicePlacement), typeof(ChoiceTextAlignment),
        typeof(LuaBlockSettings), typeof(ShaderConnection), typeof(ShaderNodeSettings), typeof(PluginNodeSettings),
    ];

    [Fact]
    public void HostForwardsEveryMovedSetting()
    {
        foreach (var type in Moved)
        {
            Assert.Same(typeof(ScriptNodeKind).Assembly, type.Assembly);
            Assert.Same(type, typeof(ScriptNode).Assembly.GetType(type.FullName!, true));
        }
    }

    [Theory]
    [InlineData(ScriptNodeKind.Choice)]
    [InlineData(ScriptNodeKind.TimedChoice)]
    public void LegacyAndNewChoicesKeepDistinctDefaultsAndEmptyOutputs(ScriptNodeKind kind)
    {
        var old = VisualScript.Parse(GraphBaselineTests.Input("timed.knegraph").Replace("TimedChoice", kind.ToString()));
        var node = VisualScript.Parse(old.Serialize()).Nodes[1];
        Assert.Null(node.ChoicePlacement);
        Assert.Null(node.ChoiceSettings);
        Assert.Equal(("", "empty"), node.Outputs().First());
        var fresh = BlockLibrary.Create(kind);
        Assert.Equal(ChoicePlacement.AboveCenter, fresh.ChoicePlacement);
        Assert.Equal(kind == ScriptNodeKind.TimedChoice, fresh.ChoiceSettings != null);
    }

    [Fact]
    public void TextInputExitsKeepTheirTargetsWithOrWithoutErrorBranch()
    {
        foreach (bool error in new[] { false, true })
        foreach (bool cancel in new[] { false, true })
        {
            var node = BlockLibrary.Create(ScriptNodeKind.TextInput);
            node.Input = new() { BranchOnResult = true, HasErrorOutput = error, HasCancelOutput = cancel };
            node.SetOutput(0, "pass");
            if (error) node.SetOutput(1, "fail");
            if (cancel) node.SetOutput(error ? 2 : 1, "back");
            Assert.Equal("pass", node.Next);
            Assert.Equal(error ? "fail" : null, node.True);
            Assert.Equal(cancel ? "back" : null, node.False);
            Assert.Equal(1 + (error ? 1 : 0) + (cancel ? 1 : 0), node.Outputs().Count());
        }
    }

    [Fact]
    public void PortsWriteBackToTheirOwnSlot()
    {
        var nodes = BlockLibrary.Definitions.Select(BlockLibrary.Create)
            .Concat(LuaCommands.Blocks.Keys.Select(VisualLuaCatalog.Create))
            .Append(new() { Kind = ScriptNodeKind.Condition })
            .Append(VisualScript.Parse(GraphBaselineTests.Input("plugin.knegraph")).Nodes[1])
            .Append(new() { Kind = ScriptNodeKind.ShaderContainer, IsShaderInvocation = true });
        foreach (var node in nodes)
        {
            if (ShaderLibrary.IsData(node)) continue;
            int count = node.Outputs().Count();
            for (int i = 0; i < count; i++) node.SetOutput(i, $"target{i}");
            Assert.Equal(Enumerable.Range(0, count).Select(i => $"target{i}"), node.Outputs().Select(p => p.Target));
            Assert.Throws<ArgumentOutOfRangeException>(() => node.SetOutput(count, null));
        }
    }

    [Fact]
    public void PaletteAndCreatedNodesMatchPreExtractionHost()
    {
        using var stream = typeof(CommandCatalogTests).Assembly.GetManifestResourceStream("GraphContract.Blocks-273cfcb.tsv")!;
        using var reader = new StreamReader(stream);
        Assert.Equal(reader.ReadToEnd().ReplaceLineEndings("\n"), Snapshot());
    }

    private static string Snapshot()
    {
        static string Hash(object value) => Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, VisualScript.JsonOptions).ReplaceLineEndings("\n"))));
        var rows = new List<string>();
        foreach (var group in BlockLibrary.Groups.Concat(LuaPalette.Groups))
            rows.Add($"Group\t{group.Id}\t{group.Title}\t{group.Color}\t{(group.Icon.Length == 0 ? "-" : group.Icon)}");
        foreach (var entry in BlockLibrary.Definitions.Concat(LuaPalette.Definitions))
        {
            // The editor creates a raw Lua comment separately from the scene comment.
            var node = entry.Kind == ScriptNodeKind.Comment && entry.Group == "lua_raw"
                ? new ScriptNode { Kind = entry.Kind, Category = entry.Group, Text = "Комментарий" }
                : BlockLibrary.Create(entry);
            node.Id = "sample";
            string shader = ShaderLibrary.IsShader(node.Kind)
                ? Hash(new { ShaderLibrary.Get(node.Kind).Inputs, Parameters = ShaderLibrary.Parameters(node.Kind) }) : "-";
            rows.Add(string.Join('\t', entry.Kind.ToString(), entry.Group, entry.LuaOperation, entry.Title,
                string.Join('|', node.Outputs().Select(port => port.Label)), Hash(entry), Hash(node), shader));
        }
        return string.Join('\n', rows) + "\n";
    }
}
