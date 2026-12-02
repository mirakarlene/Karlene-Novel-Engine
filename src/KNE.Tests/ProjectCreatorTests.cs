// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text.Json;
using Xunit;

namespace KNE.Tests;

public sealed class ProjectCreatorTests
{
    [Theory]
    [InlineData(ProjectAuthoringMode.Code, "game/scenes/main.krl")]
    [InlineData(ProjectAuthoringMode.Visual, "game/scenes/main.knegraph")]
    public async Task CreateProject_ChosenMode_PersistsPreferenceAndCreatesExactlyOneRunnableMain(ProjectAuthoringMode mode, string mainPath)
    {
        using var fixture = new TempProject();
        string path = await ProjectCreator.CreateProjectAsync("Выбранный способ", fixture.Root, mode);
        var project = await ProjectLoader.LoadProjectAsync(path);
        Assert.Equal(mode, project.Configuration.AuthoringMode);
        Assert.Equal(Path.Combine(path, mainPath.Replace('/', Path.DirectorySeparatorChar)), project.MainScenePath);
        Assert.Single(Directory.GetFiles(Path.Combine(path, "game", "scenes")));
        var scripts = GameScripts.Load(project);
        Assert.Single(scripts.Functions, f => f.Name == "main");
        Assert.Equal(mainPath, scripts.Main.Path);
        string readme = File.ReadAllText(Path.Combine(path, "README.txt"));
        Assert.StartsWith("Выбранный способ", readme);
        Assert.Contains("Лицензия — [название, версия и ссылка на текст лицензии]", readme);
        Assert.Contains("Условия использования", readme);
        Assert.Contains("Лицензия движка", readme);
        Assert.Contains("GPL-3.0-or-later", readme);
        Assert.DoesNotContain("goto(chapter)", readme);
        Assert.DoesNotContain(mainPath, readme);
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(path, "project.json")));
        Assert.Equal(mode.ToString(), json.RootElement.GetProperty("authoring_mode").GetString());

        await using var runtime = new LuaRuntime(project, _ => { }, interactive: true);
        await runtime.StartAsync();
        Assert.Equal("Добро пожаловать! Это базовая сцена.", runtime.Story.Text);
        await runtime.AdvanceAsync();
        Assert.Equal("Игрок", runtime.Story.Speaker);
        Assert.Equal("Нажмите ЛКМ, пробел или Enter, чтобы продолжить.", runtime.Story.Text);
        await runtime.AdvanceAsync();
        Assert.True(runtime.Story.Completed);
    }

    [Fact]
    public async Task EmptyProjectRequiresTheCopyrightHolderBeforeWritingAnyFiles()
    {
        using var fixture = new TempProject();
        await Assert.ThrowsAsync<InvalidDataException>(() => ProjectCreator.CreateEmptyProjectAsync(
            "Без правообладателя", fixture.Root, ProjectAuthoringMode.Code, new() { License = ProjectLicense.Mit }));
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "Без правообладателя")));
    }

    [Theory]
    [InlineData(ProjectLicense.Mit, "MIT", "MERCHANTABILITY")]
    [InlineData(ProjectLicense.Apache2, "Apache 2.0", "Grant of Patent License")]
    [InlineData(ProjectLicense.Bsd3, "BSD (3-Clause)", "endorse or promote")]
    [InlineData(ProjectLicense.Gpl3, "GNU GPL v3", "END OF TERMS AND CONDITIONS")]
    [InlineData(ProjectLicense.Lgpl3, "GNU LGPL v3", "GNU GENERAL PUBLIC LICENSE")]
    [InlineData(ProjectLicense.Mpl2, "MPL 2.0", "Exhibit B")]
    [InlineData(ProjectLicense.Agpl3, "AGPL v3", "Remote Network Interaction")]
    [InlineData(ProjectLicense.AllRightsReserved, "All Rights Reserved", "Все права защищены")]
    public async Task EmptyProjectWritesTheSelectedLicenseToItsReadme(ProjectLicense license, string title, string licenseText)
    {
        using var fixture = new TempProject();
        const string holder = "Команда проекта";
        string path = await ProjectCreator.CreateEmptyProjectAsync("Выбранная лицензия", fixture.Root, ProjectAuthoringMode.Code,
            new() { License = license, CopyrightHolder = license == ProjectLicense.Mpl2 ? "" : holder });
        string readme = File.ReadAllText(Path.Combine(path, "README.txt"));
        Assert.Contains("Лицензия — " + title, readme);
        Assert.Contains(licenseText, readme);
        Assert.DoesNotContain("Заполните этот раздел", readme);
        Assert.Contains("Лицензия движка", readme);
        if (license != ProjectLicense.Mpl2) Assert.Contains(holder, readme);
        if (license == ProjectLicense.Lgpl3) Assert.Contains("GNU LESSER GENERAL PUBLIC LICENSE", readme);
    }

    [Fact]
    public async Task CreateProject_VisualMain_OpensAsEditableConnectedGraph()
    {
        using var fixture = new TempProject();
        string path = ProjectCreator.CreateProject("Блоки", fixture.Root, ProjectAuthoringMode.Visual);
        var document = await ScriptDocument.OpenAsync(path, Path.Combine(path, "game", "scenes", "main.knegraph"));
        Assert.True(document.IsVisual);
        Assert.Equal("main", document.Graph!.FunctionName);
        var nodes = document.Graph.Nodes;
        Assert.Equal("dialogue", nodes.Single(n => n.Kind == ScriptNodeKind.Start).Next);
        Assert.Equal("continue", nodes.Single(n => n.Id == "dialogue").Next);
        Assert.Equal("end", nodes.Single(n => n.Id == "continue").Next);
        Assert.Single(nodes, n => n.Kind == ScriptNodeKind.End);
        nodes.Single(n => n.Id == "dialogue").Text = "Первая правка без преобразования кода";
        await document.SaveAsync();
        Assert.Equal("Первая правка без преобразования кода", VisualScript.Parse(File.ReadAllText(document.FilePath)).Nodes.Single(n => n.Id == "dialogue").Text);
        Assert.False(File.Exists(Path.Combine(path, "game", "scenes", "main.krl")));
    }

    [Fact]
    public void Configuration_MissingAuthoringPreference_DefaultsToCodeAndKeepsUnknownFields()
    {
        var configuration = JsonSerializer.Deserialize<ProjectConfiguration>("{\"custom\": {\"enabled\": true}}", ProjectConfiguration.JsonOptions)!;
        Assert.Equal(ProjectAuthoringMode.Code, configuration.AuthoringMode);
        configuration.AuthoringMode = ProjectAuthoringMode.Visual;
        using var saved = JsonDocument.Parse(JsonSerializer.Serialize(configuration, ProjectConfiguration.JsonOptions));
        Assert.True(saved.RootElement.GetProperty("custom").GetProperty("enabled").GetBoolean());
        Assert.Equal("Visual", saved.RootElement.GetProperty("authoring_mode").GetString());
    }

    [Fact]
    public void CreateProject_InvalidAuthoringMode_DoesNotCreateProjectOrStaging()
    {
        using var fixture = new TempProject();
        Assert.Throws<ArgumentOutOfRangeException>(() => ProjectCreator.CreateProject("Недопустимый", fixture.Root, (ProjectAuthoringMode)99));
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "Недопустимый")));
        Assert.Empty(Directory.GetDirectories(fixture.Root, ".kne-*"));
    }

    [Fact]
    public void CreateProject_CancelledVisualMode_DoesNotPublishPartialProject()
    {
        using var fixture = new TempProject();
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => ProjectCreator.CreateProject("Отмена блоков", fixture.Root, ProjectAuthoringMode.Visual, cancellation.Token));
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "Отмена блоков")));
        Assert.Empty(Directory.GetDirectories(fixture.Root, ".kne-*"));
    }

    [Fact]
    public async Task CreateProject_ProducesLoadableProjectWithExistingEntryPoints()
    {
        using var fixture = new TempProject();
        var project = await fixture.LoadAsync();
        Assert.Equal("Новелла с пробелами", project.Name);
        Assert.Equal("Новелла с пробелами", project.Title);
        Assert.Equal(Path.Combine(fixture.ProjectPath, "game", "scenes", "main.krl"), project.MainScenePath);
        Assert.Equal(Path.Combine(fixture.ProjectPath, "game", "scripts", "gamelogic.lua"), project.InitScriptPath);
        Assert.Equal(new[] { "game.json", "gamelogic.lua", "main.krl", "performance.json", "project.json", "README.txt", "README.txt", "scene-performance.json", "screens.json", "security.json", "state.json", "theme.json", "window.json" },
            project.Files.Select(f => f.FileName).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
        Assert.Contains("function main()", File.ReadAllText(project.MainScenePath));
        Assert.Empty(Directory.GetDirectories(fixture.Root, ".kne-*"));
    }

    [Fact]
    public async Task VisualProjectStartsWithVisualLuaDiagnosticsAndReportsMissingAssetsAndInvalidScripts()
    {
        using var fixture = new TempProject();
        string root = ProjectCreator.CreateProject("Visual Check", fixture.Root, ProjectAuthoringMode.Visual);
        var project = await ProjectLoader.LoadProjectAsync(root);
        Assert.EndsWith("gamelogic.vlua", project.InitScriptPath);
        Assert.False(File.Exists(Path.Combine(root, "game", "scripts", "gamelogic.lua")));
        Assert.Contains(VisualScript.Parse(await File.ReadAllTextAsync(project.InitScriptPath)).Nodes, node => node.Kind == ScriptNodeKind.Comment);
        await File.WriteAllTextAsync(Path.Combine(root, "broken.lua"), "local =");
        await File.WriteAllTextAsync(Path.Combine(root, "missing.krl"), "function missing() background('absent.png') end");
        var output = new List<string>();
        await using var runtime = new LuaRuntime(project, output.Add, interactive: true);
        await runtime.StartAsync();
        Assert.Contains(output, line => line.StartsWith("Ошибка целостности: broken.lua:", StringComparison.Ordinal));
        Assert.Contains(output, line => line.StartsWith("Ошибка целостности: missing.krl", StringComparison.Ordinal) && line.Contains("absent.png", StringComparison.Ordinal));
        Assert.Equal("Добро пожаловать! Это базовая сцена.", runtime.Story.Text);
    }

    [Fact]
    public async Task StockDiagnosticsUpdatePreservesUserEditedInitializers()
    {
        using var fixture = new TempProject();
        const string edited = ProjectDiagnosticsTemplate.Legacy + "\nstate.score = 23";
        string path = fixture.Write(ProjectDiagnosticsTemplate.CodePath, edited);
        Assert.False(await ProjectDiagnosticsTemplate.UpdateStockAsync(await fixture.LoadAsync(), CancellationToken.None));
        Assert.Equal(edited, await File.ReadAllTextAsync(path));
        await File.WriteAllTextAsync(path, ProjectDiagnosticsTemplate.Legacy);
        Assert.True(await ProjectDiagnosticsTemplate.UpdateStockAsync(await fixture.LoadAsync(), CancellationToken.None));
        Assert.Contains(ProjectDiagnosticsTemplate.Source, await File.ReadAllTextAsync(path));
    }

    [Fact]
    public void CreateProject_ExistingTarget_DoesNotOverwrite()
    {
        using var fixture = new TempProject();
        Assert.Throws<IOException>(() => ProjectCreator.CreateProject("Новелла с пробелами", fixture.Root));
        Assert.Contains("function main()", File.ReadAllText(Path.Combine(fixture.ProjectPath, "game", "scenes", "main.krl")));
        Assert.Empty(Directory.GetDirectories(fixture.Root, ".kne-*"));
    }

    [Fact]
    public void CreateProject_Cancelled_DoesNotPublishPartialProject()
    {
        using var fixture = new TempProject();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => ProjectCreator.CreateProject("Cancelled", fixture.Root, cancellation.Token));
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "Cancelled")));
        Assert.Empty(Directory.GetDirectories(fixture.Root, ".kne-*"));
    }

    [Fact]
    public void CreateProject_TraversalName_DoesNotCreateOutsideBase()
    {
        using var fixture = new TempProject();
        Assert.Throws<ArgumentException>(() => ProjectCreator.CreateProject("..\\outside", fixture.Root));
        Assert.Single(Directory.GetDirectories(fixture.Root));
    }
}
