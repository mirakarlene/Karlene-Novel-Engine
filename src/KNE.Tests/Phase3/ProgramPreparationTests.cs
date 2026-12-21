// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using Xunit;

namespace KNE.Tests.Phase3;

public sealed class ProgramPreparationTests
{
    private const string Main = "game/scenes/main.krl";
    private const string Init = "game/scripts/gamelogic.lua";

    [Fact]
    public async Task InspectionPreparationAndStartHaveSeparateEffects()
    {
        using var fixture = new TempProject();
        fixture.Write(Init, "init(2) print('late')");
        fixture.Write("z.lua", "init(-1) print('z')");
        fixture.Write("a.lua", "init(-1) print('a')");
        fixture.Write(Main, "function main() print('entry') d(nil, 'ready') end");
        var output = new List<string>();
        await using var runtime = new LuaRuntime(await fixture.LoadAsync(), output.Add, interactive: true)
            { UseLoadedProjectFiles = true };
        Assert.Equal(Main, runtime.InspectOpening(warmVm: true, trace: null).EntryPath);
        Assert.Empty(output);
        await runtime.PrepareOpeningAsync();
        await runtime.PrepareOpeningAsync();
        Assert.Equal(new[] { "a", "z", "late" }, output);
        await runtime.StartAsync();
        Assert.Equal(new[] { "a", "z", "late", "entry", "ready" }, output);
        Assert.Equal("ready", runtime.Story.Text);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CatalogReservesIdsButOnlyRequestedChunksAreGenerated(bool stepping)
    {
        using var fixture = new TempProject();
        fixture.Write(Init, "-- no diagnostics");
        fixture.Write(Main, "function main() call_scene('other') end");
        var graph = VisualScript.Create();
        graph.FunctionName = "other";
        fixture.Write("other.knegraph", graph.Serialize());
        graph.FunctionName = "unused";
        fixture.Write("unused.knegraph", graph.Serialize());
        graph.FunctionName = "unfinished";
        graph.Nodes.Clear();
        fixture.Write("unfinished.knegraph", graph.Serialize());
        var project = await fixture.LoadAsync();
        project.Engine.Performance.Preloading = true;
        project.Engine.Performance.PreloadScenes = 2;
        var draft = new EditorPreviewSource(Main, File.ReadAllText(project.MainScenePath), StepCommands: stepping);
        var host = new ProjectProgramSource(project, draft, false, false, true);
        var opening = host.Inspect();
        var catalog = Assert.IsType<GameScripts>(host.Catalog);
        Assert.All(catalog.Files, file => Assert.Null(file.Graph));
        var prepared = host.Prepare();
        Assert.Equal(opening.EntryPath, prepared.EntryPath);
        Assert.Equal(new[] { Main, "other.knegraph" }, prepared.Source.OpeningScenes());
        Assert.Equal(0, catalog.CompiledGraphCount);

        var unused = catalog.FindFile("unused.knegraph");
        Assert.Contains("function unused()", catalog.DiagnosticCode(unused, catalog.GraphFor(unused)!));
        Assert.Equal(0, catalog.CompiledGraphCount);
        var reference = GameScripts.Load(project, draft, pluginsEnabled: false);
        var frames = FrameCatalog.Load(project, reference, draft);
        var entry = Assert.Single(frames.Entries, x => x.File == "other.knegraph" && x.NodeId == "dialogue");
        var source = prepared.Source.SceneCode(entry.File);
        Assert.Equal(reference.GraphSource(reference.FindFile(entry.File), stepping), source);
        Assert.Equal(entry.Identity, prepared.Source.ResolveFrame(entry.File, entry.Line, entry.NodeId));
        Assert.Same(source, prepared.Source.SceneCode(entry.File));
        Assert.Equal(1, catalog.CompiledGraphCount);
        Assert.Throws<InvalidDataException>(() => prepared.Source.SceneCode("unfinished.knegraph"));
        Assert.Equal(1, catalog.CompiledGraphCount);
    }

    [Fact]
    public async Task DraftSourceAndSameLineCallsStayWithTheirOwnRevision()
    {
        using var fixture = new TempProject();
        fixture.Write(Init, "-- no diagnostics");
        string file = fixture.Write(Main, "function main() d(nil,'disk') end");
        var project = await fixture.LoadAsync();
        var draft = new EditorPreviewSource(Main, "\nfunction main() d(nil,'first') d(nil,'second') end", "main", false);
        var source = new ProjectProgramSource(project, draft, true, false, false);
        var prepared = source.Prepare();
        var entry = Assert.Single(prepared.Functions, f => f.Name == "main");
        Assert.Equal(2, entry.Line);
        Assert.Equal(Main, entry.Path);
        Assert.Equal("main", prepared.Source.EntryFunction(Main, false));
        var chunk = prepared.Source.SceneCode(Main);
        var calls = FrameCatalog.Load(project, GameScripts.Load(project, draft), draft).Entries
            .Where(x => x.File == Main && x.HasText).ToArray();
        Assert.Equal(2, calls.Length);
        Assert.NotEqual(calls[0].Identity, calls[1].Identity);
        foreach (var call in calls)
        {
            Assert.Contains(call.Key, chunk);
            Assert.Equal(call.Identity, prepared.Source.ResolveFrame(file, call.Line, key: call.Key));
        }
        Assert.Contains("disk", File.ReadAllText(file));
        Assert.DoesNotContain("disk", chunk);
        Assert.Contains("disk", new ProjectProgramSource(project, null, false, false, false).Prepare().Source.SceneCode(Main));
    }

    [Fact]
    public async Task RestoreRescansDiskAndDiscardsAnAlreadyInspectedRevision()
    {
        using var fixture = new TempProject();
        fixture.Write(Init, "-- no diagnostics");
        const string original = "function main() d(nil,'original') end";
        fixture.Write(Main, original);
        var project = await fixture.LoadAsync();
        await using var writer = new LuaRuntime(project, _ => { }, interactive: true);
        await writer.StartAsync();
        var point = await writer.GetCheckpointAsync();
        fixture.Write(Main, "function main() d(nil,'stale') end");
        await using var reader = new LuaRuntime(project, _ => { }, interactive: true) { UseLoadedProjectFiles = true };
        reader.InspectOpening(warmVm: false, trace: null);
        await Assert.ThrowsAsync<InvalidDataException>(() => reader.RestoreAsync(point));
        fixture.Write(Main, original);
        await reader.RestoreAsync(point);
        Assert.Equal("original", reader.Story.Text);
        fixture.Write("added.lua", "function added() end");
        await Assert.ThrowsAsync<InvalidDataException>(() => reader.RestoreAsync(point));
        Assert.Equal("original", reader.Story.Text);
    }
}
