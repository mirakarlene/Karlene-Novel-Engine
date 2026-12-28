// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;
using System.Text.Json;
using Xunit;

namespace KNE.Plugins.Sdk.Tests;

public sealed class ManifestTests
{
    private static ExtensionManifest Empty => new(2, "demo", "script.lua", []) { Roles = [ExtensionRole.Worker] };

    [Fact]
    public void MetadataAndBoundsRoundTripWithoutGrantingDefaults()
    {
        var data = Empty with
        {
            Name = "Пример", Author = "Author", CreatedAt = new(2026, 12, 1),
            ReadmeFile = "help.txt", License = "MIT", Version = "v3-beta",
            CreatedWithKne = "Alpha-1.0.0 InDev", MinimumKneVersion = "1.1", MaximumKneVersion = "2.0.0",
            LoadOnDemand = true
        };
        var parsed = ExtensionManifest.Parse(data.ToUtf8());
        Assert.Equal(data.ToUtf8(), parsed.ToUtf8());
        Assert.True(parsed.SupportsEngine(new(1,1,0,0)));
        Assert.True(parsed.SupportsEngine(new(2,0)));
        Assert.False(parsed.SupportsEngine(new(1,0,99)));
        Assert.False(parsed.SupportsEngine(new(2,0,0,1)));
        Assert.Empty(parsed.Permissions);
        Assert.Throws<InvalidDataException>(() => (data with { MaximumKneVersion = "1.0" }).Validate());
        Assert.Throws<InvalidDataException>(() => (data with { MinimumKneVersion = "1.0-day" }).Validate());
        Assert.Throws<InvalidDataException>(() => (data with { Readme = new string('я', 65536) }).ToUtf8());
    }

    [Theory]
    [InlineData("\"roles\":[\"Worker\",\"Worker\"]")]
    [InlineData("\"roles\":[\"Editor, Player\"]")]
    [InlineData("\"roles\":[\"Worker\"],\"permissions\":[\"Network\",\"Network\"]")]
    [InlineData("\"roles\":[\"Worker\"],\"permissions\":[\"Other\"]")]
    [InlineData("\"roles\":[\"Worker\"],\"permissions\":[1]")]
    [InlineData("\"roles\":[\"Worker\"],\"permissions\":[\"1\"]")]
    [InlineData("\"roles\":[\"Worker\"],\"permissions\":[\"Blocks, Network\"]")]
    [InlineData("\"roles\":[\"Worker\"],\"permissions\":null")]
    [InlineData("\"roles\":[\"Worker\"],\"kne_format_version\":2")]
    [InlineData("\"roles\":[\"Worker\"],\"ApiVersion\":1")]
    public void RejectsUnknownOrAmbiguousFields(string extra)
    {
        var json = $$"""{"apiVersion":2,"id":"x","source":"x.lua","contributions":[],{{extra}}}""";
        var error = Record.Exception(() => ExtensionManifest.Parse(Encoding.UTF8.GetBytes(json)));
        Assert.True(error is JsonException or InvalidDataException, error?.ToString());
    }

    [Fact]
    public void RoleAndPermissionMustCoverAllContributions()
    {
        Assert.Throws<InvalidDataException>(() => (Empty with { Roles = [] }).Validate());
        Assert.Throws<InvalidDataException>(() => (Empty with { Source = "x.cs" }).Validate());
        Assert.Throws<InvalidDataException>(() => (Empty with { Id = "bad id" }).Validate());
        Assert.Throws<InvalidDataException>(() => (Empty with { Roles = [ExtensionRole.Editor], LoadOnDemand = true }).Validate());
        var block = Empty with { Contributions = [new("demo.block", ExtensionKind.Block)] };
        Assert.Throws<InvalidDataException>(() => (block with { Permissions = [ExtensionPermission.Blocks] }).Validate());
        var both = block with { Roles = [ExtensionRole.Editor, ExtensionRole.Worker] };
        Assert.Throws<InvalidDataException>(() => both.Validate());
        (both with { Permissions = [ExtensionPermission.Blocks] }).Validate();
        var command = both with { Contributions = [new("do", ExtensionKind.EditorCommand)] };
        Assert.Throws<InvalidDataException>(() => command.Validate());
        Assert.Throws<InvalidDataException>(() => (command with { Permissions = [ExtensionPermission.UserInterface] }).Validate());
        (command with { Permissions = [ExtensionPermission.UserInterface, ExtensionPermission.ReadGraph, ExtensionPermission.EditGraph] }).Validate();
    }

    [Theory]
    [InlineData(ExtensionKind.Validator, ExtensionPermission.ReadGraph)]
    [InlineData(ExtensionKind.Translation, ExtensionPermission.ReadGraph, ExtensionPermission.EditGraph)]
    [InlineData(ExtensionKind.Theme, ExtensionPermission.UserInterface)]
    [InlineData(ExtensionKind.EditorCommand, ExtensionPermission.UserInterface, ExtensionPermission.ReadGraph, ExtensionPermission.EditGraph)]
    public void StrictEditorRights(ExtensionKind kind, params ExtensionPermission[] rights)
    {
        var data = Empty with { Roles = [ExtensionRole.Editor], Contributions = [new("r", kind)], Permissions = [..rights] };
        data.Validate();
        foreach (var right in rights)
            Assert.Throws<InvalidDataException>(() => (data with { Permissions = data.Permissions.Remove(right) }).Validate());
        Assert.Throws<InvalidDataException>(() => (data with { Roles = [ExtensionRole.Player] }).Validate());
    }
}
