// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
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

        var result = await ProjectAnalyzer.AnalyzeInputsAsync(input, default);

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
    public async Task FrameOrderMatchesRuntimeEvenWithMixedCaseAndNoReread()
    {
        using var fixture = new TempProject();
        string path = fixture.Write("Z.krl", "function last()\n d('x', 'old')\nend");
        fixture.Write("a.knegraph", GraphBaselineTests.Input("timed.knegraph"));
        var expected = FrameCatalog.Load(await fixture.LoadAsync());
        await using var input = new SavedAnalysisInput(fixture.ProjectPath, default);
        await ProjectAnalyzer.AnalyzeInputsAsync(input, default);
        File.WriteAllText(path, "function changed() end");
        Assert.Equal(expected.Entries, input.FinishFrames(default)!.Entries);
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
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ProjectAnalyzer.AnalyzeInputsAsync(input, cancellation.Token));
        Assert.Equal(["read:first.lua", "check"], input.Events);
    }

    internal sealed class MemoryInput(Dictionary<string, string?> documents) : IAnalysisInput
    {
        internal readonly List<string> Events = [];
        internal bool FailFirstCheck { get; set; }
        internal Action? DuringCheck { get; init; }
        public string Name => "In-memory";
        public IReadOnlyList<string> Warnings => [];
        public IEnumerable<string> Documents => documents.Keys;
        public Task<ProjectConfiguration> ReadConfigurationAsync(CancellationToken token) => Task.FromResult(new ProjectConfiguration());
        public IEnumerable<string> EntryErrors(ProjectConfiguration configuration) => [];
        public GraphicsFacts Graphics() => new("veldrid", "Veldrid", "", 0);
        public Task<string?> ReadAsync(string path, CancellationToken token)
        {
            Events.Add("read:" + path);
            return Task.FromResult<string?>(documents[path] ?? throw new IOException("unreadable"));
        }
        public AssetFacts Asset(AssetKind kind, string resource) => new(true, 8192, 128);
        public (string Target, string Screen) CheckShader(string path, VisualScript graph) => throw new NotSupportedException();
        public IEnumerable<PluginDiagnostic> Validate(VisualScript graph) => [];
        public Task<SyntaxCheckResult> CheckSyntaxAsync(string prepared, CancellationToken token)
        {
            Events.Add("check");
            DuringCheck?.Invoke();
            if (FailFirstCheck) { FailFirstCheck = false; throw new IOException("worker unavailable"); }
            return Task.FromResult(new SyntaxCheckResult());
        }
        public void RecordCode(string path, string prepared, CancellationToken token) { }
        public void RecordGraph(string path, VisualScript graph, IReadOnlyDictionary<string, int>? lines, CancellationToken token) { }
    }
}
