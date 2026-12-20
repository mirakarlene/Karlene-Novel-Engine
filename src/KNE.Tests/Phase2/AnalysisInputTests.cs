// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using KNE.Analysis;
using Xunit;

namespace KNE.Tests.Phase2;

public sealed class AnalysisInputTests
{
    [Fact]
    public void TokenLinesIncludeMultilineStringsCommentsAndMixedNewlines()
    {
        const string text = "--[[a\rb\r\nc]]\nd('x', [[one\ntwo]])\rnext_scene()";
        var tokens = LuaAnalysisSyntax.Lex(text);
        Assert.Equal(4, tokens[0].Line);
        Assert.Equal(6, tokens.Single(t => t.Text == "next_scene").Line);
        Assert.Equal(4, tokens.Single(t => t.Text.StartsWith("[[", StringComparison.Ordinal)).Line);
    }

    [Fact]
    public async Task SequentialScanResolvesLaterDeclarationsAndContinuesAfterReadAndWorkerErrors()
    {
        var input = new MemoryInput(new()
        {
            ["a.krl"] = "function main() if state.flag then list_get('items', 1) end call_scene('other') end",
            ["broken.lua"] = null,
            ["later.lua"] = "state.flag = true create_list('items') function other() background('giant.png') end"
        }) { FailFirstCheck = true };

        var result = await AnalysisRules.AnalyzeAsync(input, default);

        Assert.Equal(["read:a.krl", "check", "read:broken.lua", "read:later.lua", "check"], input.Events);
        Assert.Contains(result.Findings, f => f.Code == "KNE007" && f.File == "a.krl");
        Assert.Contains(result.Findings, f => f.Code == "KNE006" && f.File == "broken.lua");
        Assert.Contains(result.Findings, f => f.Code == "KNE325" && f.File == "later.lua");
        Assert.DoesNotContain(result.Findings, f => f.Code is "KNE207" or "KNE210" or "KNE203" or "KNE316");
    }

    [Fact]
    public async Task SavedFilesAndDraftsHaveSeparateConsumers()
    {
        using var fixture = new TempProject();
        string file = fixture.Write("game/scenes/main.krl", "function main() d('N','saved') call_scene('missing') end");
        var project = await fixture.LoadAsync();
        var drafts = new Dictionary<string, string>
        {
            [file] = "function main() d('N','draft') call_scene('fresh') end",
            [Path.Combine(fixture.ProjectPath, "fresh.krl")] = "function fresh() end"
        };

        var index = await SceneNavigationIndex.BuildAsync(project, drafts);
        Assert.Contains(index.Nodes, n => n.Function == "fresh" && n.Reachable);
        Assert.Empty(index.Nodes.Single(n => n.Function == "main").Errors);
        var texts = await GameTextCatalog.ReadAsync(project, drafts, default);
        Assert.Contains(texts.Entries, x => x.Text == "draft");
        Assert.DoesNotContain(texts.Entries, x => x.Text == "saved");
        var report = await ProjectAnalyzer.AnalyzeAsync(project.Path);
        Assert.Contains(report.Findings, f => f.Code == "KNE203" && f.Message.Contains("missing"));
        string scan = await ProjectSystemScan.RunAsync(project, "statistics", default);
        Assert.Contains("statistics", scan);
        Assert.Contains("missing", scan);
        Assert.DoesNotContain("fresh", scan);
    }

    [Fact]
    public async Task BadSettingsAndInvalidGraphDoNotHideLaterSyntaxErrorsOrShiftFrameIds()
    {
        using var fixture = new TempProject();
        fixture.Write("engine/performance.json", "{");
        fixture.Write("bad.knegraph", GraphBaselineTests.Input("invalid.knegraph"));
        fixture.Write("last.lua", "function last() d('x','y') local bad = ) end");
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Contains(result.Findings, f => f.Code == "KNE009");
        Assert.Contains(result.Findings, f => f.Code == "KNE006" && f.File == "bad.knegraph");
        Assert.Contains(result.Findings, f => f.Code == "KNE100" && f.File == "last.lua");
        Assert.All(result.Findings, f => Assert.Null(f.Frame));
    }

    [Fact]
    public async Task HostMapsPortableFindingsToTheOriginalLineAndBlockInEachScene()
    {
        using var fixture = new TempProject();
        const string main = "game/scenes/main.krl";
        fixture.Write(main, $"function main()\n d('x','{new string('a', 501)}')\n call(timed)\nend");
        // Node IDs are local to a document. The same choice in another scene
        // must never steal the frame of the selected diagnostic.
        string graph = GraphBaselineTests.Input("timed.knegraph");
        fixture.Write("game/scenes/timed.knegraph", graph);
        fixture.Write("game/scenes/other.knegraph", graph.Replace("\"timed\"", "\"other\""));
        var catalog = FrameCatalog.Load(await fixture.LoadAsync());
        await using var input = new SavedAnalysisInput(fixture.ProjectPath, default);
        var portable = await AnalysisRules.AnalyzeAsync(input);
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Equal(portable.Findings.Select(f => (f.Code, f.Severity.ToString(), f.File, f.Line, f.BlockId, f.Message)),
            result.Findings.Select(f => (f.Code, f.Severity.ToString(), f.File, f.Line, f.BlockId, f.Message)));
        var line = Assert.Single(result.Findings, f => f.Code == "KNE312");
        Assert.Equal((main, 2), (line.File, line.Line));
        Assert.StartsWith(" d(", File.ReadLines(Path.Combine(fixture.ProjectPath, line.File)).ElementAt(line.Line!.Value - 1));
        Assert.NotNull(line.Frame);
        Assert.Equal(catalog.Resolve(main, 2), line.Frame);
        var blocks = result.Findings.Where(f => f.Code == "KNE309").ToArray();
        Assert.Equal(2, blocks.Length);
        Assert.NotEqual(blocks[0].Frame, blocks[1].Frame);
        foreach (var block in blocks)
        {
            var scene = VisualScript.Parse(File.ReadAllText(Path.Combine(fixture.ProjectPath, block.File)));
            Assert.Equal(ScriptNodeKind.TimedChoice, scene.Nodes.Single(n => n.Id == block.BlockId).Kind);
            Assert.NotNull(block.Frame);
            Assert.Equal(catalog.Entries.Single(e => e.File == block.File && e.NodeId == block.BlockId).Identity, block.Frame);
        }
    }

    [Fact]
    public async Task FrameOrderMatchesRuntimeEvenWithMixedCaseAndNoReread()
    {
        using var fixture = new TempProject();
        string path = fixture.Write("Z.krl", "function last()\n d('x', 'old')\nend");
        fixture.Write("a.knegraph", GraphBaselineTests.Input("timed.knegraph"));
        var expected = FrameCatalog.Load(await fixture.LoadAsync());
        await using var input = new SavedAnalysisInput(fixture.ProjectPath, default);
        await AnalysisRules.AnalyzeAsync(input, default);
        File.WriteAllText(path, "function changed() end");
        Assert.Equal(expected.Entries, input.FinishFrames(default)!.Entries);
    }

    [Fact]
    public async Task SyntaxWorkerAcceptsTheExactJsonLimitAndRejectsAnExtraCharacter()
    {
        await using var session = new SyntaxCheckSession();
        // The limit applies to serialized JSON. Keep the payload an ASCII Lua
        // comment so its size is exact and the test never runs a game script.
        int overhead = JsonSerializer.Serialize(new SyntaxCheckRequest("--")).Length;
        string source = "--" + new string('x', 16_000_000 - overhead);
        Assert.Null((await session.CheckAsync(source, default)).Error);
        int worker = Assert.IsType<int>(session.WorkerId);
        Assert.Equal("Сценарий превышает размер сообщения анализатора.",
            (await session.CheckAsync(source + "x", default)).Error);
        Assert.Null((await session.CheckAsync("return 1", default)).Error);
        Assert.Equal(worker, session.WorkerId);
    }

    [Fact]
    public async Task CancelDuringSyntaxCheckWaitsForThisWorkerToExit()
    {
        await using var session = new SyntaxCheckSession();
        using var cancellation = new CancellationTokenSource();
        // Keep the pipe busy during cold start. Observe only this session's PID.
        var request = session.CheckAsync("--" + new string('x', 1_000_000), cancellation.Token);
        using var process = Process.GetProcessById(Assert.IsType<int>(session.WorkerId));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.True(process.HasExited);
        Assert.Null(session.WorkerId);
    }

    [Fact]
    public async Task CancelDuringScanStopsBeforeReadingNextFile()
    {
        using var cancellation = new CancellationTokenSource();
        var input = new MemoryInput(new() { ["first.lua"] = "x = 1", ["next.lua"] = "y = 1" })
        { DuringCheck = cancellation.Cancel };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AnalysisRules.AnalyzeAsync(input, cancellation.Token));
        Assert.Equal(["read:first.lua", "check"], input.Events);
    }

    internal sealed class MemoryInput(Dictionary<string, string?> documents) : HostAnalysisInput
    {
        internal readonly List<string> Events = [];
        internal bool FailFirstCheck { get; set; }
        internal Action? DuringCheck { get; init; }
        public override string Name => "In-memory";
        public override IReadOnlyList<string> Warnings => [];
        public override IEnumerable<string> Documents => documents.Keys;
        public override Task<AnalysisProject> ReadConfigurationAsync(CancellationToken token) =>
            Task.FromResult(new AnalysisProject(Name, null, [], []));
        public override GraphicsFacts Graphics() => new("veldrid", "Veldrid", "", 0);
        public override Task<string?> ReadAsync(string path, CancellationToken token)
        {
            Events.Add("read:" + path);
            return Task.FromResult<string?>(documents[path] ?? throw new IOException("unreadable"));
        }
        public override AssetFacts Asset(AssetKind kind, string resource) => new(true, 8192, 128);
        public override (string Target, string Screen) CheckShader(string path, GraphDocumentData graph) => throw new NotSupportedException();
        public override Task<SyntaxResult> CheckSyntaxAsync(string path, string prepared, CancellationToken token)
        {
            Events.Add("check");
            DuringCheck?.Invoke();
            if (FailFirstCheck) { FailFirstCheck = false; throw new IOException("worker unavailable"); }
            return Task.FromResult(new SyntaxResult());
        }
    }
}
