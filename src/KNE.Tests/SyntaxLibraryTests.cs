// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using Xunit;

namespace KNE.Tests;

public sealed class SyntaxLibraryTests
{
    [Fact]
    public void SystemCalls_HighlightingCompilerAndPermissionsShareOneCatalogue()
    {
        Assert.Equal(SystemBlocks.All.Count, LuaSystemFunctions.NamesById.Count);
        Assert.Equal(SystemBlocks.All.Count, LuaSystemFunctions.Names.Count);
        foreach (var (kind, block) in SystemBlocks.All)
        {
            string name = block.Function;
            Assert.Equal(LuaTokenKind.Function, LuaSyntax.Parse(name + "()")[0].Kind);
            // These legacy dispatch boundaries are independent of the new flags.
            bool file = kind is >= ScriptNodeKind.FileRead and <= ScriptNodeKind.DirectoryCreate;
            bool consent = file || kind is ScriptNodeKind.ProjectPath or ScriptNodeKind.FreezeScan;
            Assert.Equal(file, SystemBlocks.FileFunctions.Contains(name));
            Assert.Equal(consent, SystemBlocks.UsesFileSystem(name));
            Assert.Equal(consent, LuaSource.UsesFileSystem("local alias = " + name));
            Assert.Equal(consent, LuaSource.InspectOpening(name + "()").UsesFiles);

            string masked = $"-- {name}\r\n--[==[ {name} ]==]\nlocal s = '{name}' .. \"{name}\" .. [=[{name}]=]";
            Assert.False(LuaSource.InspectOpening(masked).UsesFiles);
            Assert.False(LuaSource.UsesFileSystem(masked));
            Assert.DoesNotContain(LuaSyntax.Parse(masked), t => t.Kind == LuaTokenKind.Function);
        }
        Assert.False(LuaSource.UsesFileSystem("READ_TEXT_FILE() read_text_file_extra()"));
    }

    [Fact]
    public void Opening_PreservesOffsetsAndLinesBeforeRewritingGameplayGoto()
    {
        const string text = "-- 😀 goto('skip')\r\n\tfunction main()\r\n  goto('next')\nend";
        var declaration = Assert.Single(LuaSource.FunctionPositions(text));
        Assert.Equal(2, declaration.Function.Line);
        Assert.Equal(text.IndexOf("main", StringComparison.Ordinal), declaration.Offset);
        var opening = LuaSource.InspectOpening(text);
        Assert.Equal(declaration.Function, Assert.Single(opening.Functions));
        Assert.Equal(text.Replace("goto('next')", "goto_scene('next')"), opening.Executable);
        Assert.Equal(2, LuaSource.FirstExecutableLine(text));
        Assert.Equal("        ", LuaIndentation.ForNewLine(text, text.LastIndexOf(")\r", StringComparison.Ordinal) + 1));
    }

    [Fact]
    public void ReadingStyleAndPauseMetadataDoesNotExtendSerializedRecords()
    {
        var document = InlineText.Parse("{normal}{s}x{/s}{/normal}{input}");
        var run = Assert.Single(document.Runs);
        Assert.True(run.IgnoresEffect());
        Assert.True(run.GetStyle().Strike);
        Assert.Equal("input", Assert.Single(document.Pauses).GetMarker());
        var json = JsonSerializer.SerializeToElement(document);
        Assert.Equal(["Start", "Length", "Color", "Bold", "Italic", "Size", "Font"],
            json.GetProperty("Runs")[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal(["Offset", "Seconds"], json.GetProperty("Pauses")[0].EnumerateObject().Select(p => p.Name));
    }
}
