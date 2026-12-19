// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace KNE.Tests;

public sealed class ProjectConfigurationContractTests
{
    [Fact]
    public async Task RenamePreservesLegacyNameAndUnknownFieldsInEverySection()
    {
        using var fixture = new TempProject();
        const string original = """
            {
              "name": "Старое имя", "authoring_mode": "Visual", "kne_format_version": 2,
              "metadata": { "name": " ", "creation_name": "original", "custom": [1, null, false] },
              "game_info": { "title": "", "extra": { "enabled": true } },
              "entry_points": { "main_scene": "game/scenes/main.krl", "init_script": "game/scripts/game_init.lua",
                                "splash_seconds": 0, "hook": "сценарий" },
              "extension": { "value": [1, 2, 3] }
            }
            """;
        string file = fixture.Write("project.json", original);
        fixture.Write("game/scripts/gamelogic.lua", "-- legacy fallback");
        var project = await fixture.LoadAsync();
        Assert.Equal("Старое имя", project.Name);
        Assert.Equal(project.Name, project.Title);
        Assert.Equal("gamelogic.lua", Path.GetFileName(project.InitScriptPath));
        Assert.Equal(ProjectAuthoringMode.Visual, project.Configuration.AuthoringMode);

        // Check the document on disk, including the configured legacy entry point.
        // Resolving its current file must not replace the original declaration.
        await ProjectMaintenance.RenameAsync(project, "Новое имя");
        var saved = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
        var expected = JsonNode.Parse(original)!;
        expected["name"] = "Новое имя";
        expected["metadata"]!["name"] = "Новое имя";
        expected["metadata"]!["version"] = "1.0.0";
        expected["metadata"]!["kne_version"] = "1.0.0";
        expected["game_info"]!["title"] = "Новое имя";
        expected["game_info"]!["description"] = "";
        Assert.True(JsonNode.DeepEquals(expected, saved), saved.ToJsonString());
        var reopened = await fixture.LoadAsync();
        Assert.Equal("Новое имя", reopened.Name);
        Assert.Equal("original", reopened.CreationName);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"name":" ", "metadata":null, "game_info":null, "entry_points":null}""")]
    [InlineData("""{"metadata":{"name":""}, "game_info":{"title":" "}, "entry_points":{"main_scene":""}}""")]
    public async Task EmptyValuesKeepDefaultsWithoutRewritingTheProject(string json)
    {
        using var fixture = new TempProject();
        string file = fixture.Write("project.json", json);
        // A read-only share also catches attempts to replace the file with identical bytes.
        using var readOnly = File.OpenRead(file);
        var project = await fixture.LoadAsync();
        Assert.Equal(Path.GetFileName(fixture.ProjectPath), project.Name);
        Assert.Equal(project.Name, project.Title);
        Assert.Equal(ProjectAuthoringMode.Code, project.Configuration.AuthoringMode);
        Assert.Equal("main.krl", Path.GetFileName(project.MainScenePath));
        Assert.Null(project.Configuration.EngineFormatVersion);
        Assert.Equal(json, await File.ReadAllTextAsync(file));
    }

    [Fact]
    public async Task FutureFormatIsReportedByTheHostBeforeAnyRewrite()
    {
        using var fixture = new TempProject();
        int next = ProjectCompatibility.CurrentFormatVersion + 1;
        string json = $$"""{"kne_format_version":{{next}}, "extra":true}""";
        string file = fixture.Write("project.json", json);
        using var readOnly = File.OpenRead(file);
        var config = JsonSerializer.Deserialize<ProjectConfiguration>(json, ProjectConfiguration.JsonOptions)!;
        Assert.Equal(next, config.EngineFormatVersion);
        var error = await Assert.ThrowsAsync<InvalidDataException>(fixture.LoadAsync);
        var issue = Assert.IsType<ProjectCompatibilityIssue>(ProjectCompatibility.FromError(error));
        Assert.Equal("project.json", issue.File);
        Assert.True(issue.NewerEngine);
        Assert.False(issue.CanMigrate);
        Assert.Equal(json, await File.ReadAllTextAsync(file));
    }
}
