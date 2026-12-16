// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;

namespace KNE.Tests;

public sealed class ProjectAnalyzerTests
{
    [Fact]
    public async Task Analyze_GraphFindingsUseSourceBlocksAndProveArithmeticBeforeReportingErrors()
    {
        using var fixture = new TempProject();
        const string scene = "game/scenes/main.knegraph";
        File.Delete(Path.Combine(fixture.ProjectPath, "game/scenes/main.krl"));
        var config = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(fixture.ProjectPath, "project.json")))!;
        config["entry_points"]!["main_scene"] = scene;
        config["metadata"]!["default_language"] = "en";
        fixture.Write("project.json", config.ToJsonString());
        fixture.Write("engine/game.json", """{"auto_save":false,"rollback_depth":501}""");
        fixture.Write("engine/state.json", """{"locked":true}""");

        var graph = new VisualScript
        {
            FunctionName = "main",
            Nodes =
            [
                new() { Id = "start", Kind = ScriptNodeKind.Start, Next = "label" },
                new() { Id = "label", Kind = ScriptNodeKind.SetVariable, Variable = "label", Value = "слово", ValueKind = ScriptValueKind.String, Next = "divide" },
                new() { Id = "divide", Kind = ScriptNodeKind.Formula, Calculation = new() { Steps = [new("zero", "2 - 2"), new("result", "label + (1 / zero)")] }, Next = "create" },
                new() { Id = "create", Kind = ScriptNodeKind.CreateList, Logic = new() { InitialValues = "[1]" }, Next = "insert" },
                new() { Id = "insert", Kind = ScriptNodeKind.ListInsert, Logic = new() { Index = new("number", "1") }, Next = "index" },
                new() { Id = "index", Kind = ScriptNodeKind.ListGet, Logic = new() { Index = new("number", "2") }, Next = "missing" },
                new() { Id = "missing", Kind = ScriptNodeKind.ListLength, Logic = new() { List = "never_created" }, Next = "condition" },
                new() { Id = "condition", Kind = ScriptNodeKind.Condition, Variable = "not_initialized", True = "random", False = "random" },
                new() { Id = "random", Kind = ScriptNodeKind.RandomBranch, Options = [new() { Target = "input" }] },
                new() { Id = "input", Kind = ScriptNodeKind.TextInput, Next = "pause" },
                new() { Id = "pause", Kind = ScriptNodeKind.TextPause, Duration = 61, Next = "long" },
                new() { Id = "long", Kind = ScriptNodeKind.Dialogue, Text = new string('я', 501), Next = "duplicate" },
                new() { Id = "duplicate", Kind = ScriptNodeKind.Dialogue, Text = new string('я', 501), Next = "choice" },
                new() { Id = "choice", Kind = ScriptNodeKind.Choice,
                    Options = [new() { Text = "", Target = "title", Lock = new() }, new() { Text = "Нет", Target = "title", Lock = new() }] },
                new() { Id = "title", Kind = ScriptNodeKind.Title, Text = "Финал", Next = "anchor" },
                new() { Id = "anchor", Kind = ScriptNodeKind.SendFlow, Target = "missing_anchor" }
            ]
        };
        fixture.Write(scene, graph.Serialize());

        var report = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        AssertFinding("KNE205", "anchor", ProjectDiagnosticSeverity.Error);
        AssertFinding("KNE207", "condition", ProjectDiagnosticSeverity.Error);
        AssertFinding("KNE208", "divide", ProjectDiagnosticSeverity.Error);
        AssertFinding("KNE209", "index", ProjectDiagnosticSeverity.Error);
        AssertFinding("KNE210", "missing", ProjectDiagnosticSeverity.Error);
        AssertFinding("KNE211", "divide", ProjectDiagnosticSeverity.Error);
        AssertFinding("KNE311", "choice", ProjectDiagnosticSeverity.Warning);
        AssertFinding("KNE312", "long", ProjectDiagnosticSeverity.Warning);
        AssertFinding("KNE313", "title", ProjectDiagnosticSeverity.Warning);
        AssertFinding("KNE314", "input", ProjectDiagnosticSeverity.Warning);
        AssertFinding("KNE315", "random", ProjectDiagnosticSeverity.Warning);
        AssertFinding("KNE701", "pause", ProjectDiagnosticSeverity.Information);
        AssertFinding("KNE703", "duplicate", ProjectDiagnosticSeverity.Information);
        AssertFinding("KNE706", "long", ProjectDiagnosticSeverity.Information);
        AssertFinding("KNE707", "input", ProjectDiagnosticSeverity.Information);
        Assert.Contains(report.Findings, f => f is { Code: "KNE324", File: "engine/game.json", Severity: ProjectDiagnosticSeverity.Warning });
        Assert.Contains(report.Findings, f => f is { Code: "KNE708", File: "engine/game.json", Severity: ProjectDiagnosticSeverity.Information });
        Assert.DoesNotContain(report.Findings, f => f.Code == "KNE209" && f.BlockId == "insert");
        Assert.DoesNotContain(report.Findings, f => f.Code == "KNE207" && f.BlockId == "choice");

        void AssertFinding(string code, string block, ProjectDiagnosticSeverity severity) =>
            Assert.Contains(report.Findings, item => item.Code == code && item.File == scene && item.BlockId == block && item.Severity == severity);
    }

    [Theory]
    [InlineData(64, false)]
    [InlineData(65, true)]
    public async Task Analyze_CallDepthOnlyErrorsBeyondLimit_AndDistinguishesUnconditionalGoto(int count, bool overLimit)
    {
        using var fixture = new TempProject();
        var functions = Enumerable.Range(0, count).Select(i =>
            $"function {(i == 0 ? "main" : $"f{i}")}() {(i + 1 == count ? "d(nil, 'last')" : $"call_scene('f{i + 1}')")} end");
        fixture.Write("game/scenes/main.krl", string.Join('\n', functions) +
            "\nfunction tail_loop() goto_scene('tail_loop') end" +
            "\nfunction guarded() if condition then goto_scene('guarded') end end");
        var report = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Equal(overLimit, report.Findings.Any(item => item is { Code: "KNE206", Line: 1, Severity: ProjectDiagnosticSeverity.Error }));
        var loop = Assert.Single(report.Findings, item => item.Code == "KNE104");
        Assert.Equal(count + 1, loop.Line);
    }

    [Fact]
    public async Task Analyze_InvalidProjectFormatAndShaderTopologyHaveDedicatedCodes()
    {
        using var fixture = new TempProject();
        var config = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(fixture.ProjectPath, "project.json")))!;
        config["kne_format_version"] = 999;
        fixture.Write("project.json", config.ToJsonString());
        fixture.Write("engine/invalid.json", "{");
        var missingOutput = ShaderGraphCompiler.Create();
        missingOutput.Nodes.RemoveAll(node => node.Kind == ScriptNodeKind.ShaderOutput);
        fixture.Write("missing.kneshader", missingOutput.Serialize());
        var cycle = ShaderGraphCompiler.Create();
        cycle.Nodes.Add(new() { Id = "cycle", Kind = ScriptNodeKind.ShaderInvert,
            Shader = new() { Inputs = new() { ["Color"] = new("cycle") } } });
        fixture.Write("cycle.kneshader", cycle.Serialize());
        var report = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Contains(report.Findings, item => item is { Code: "KNE010", File: "project.json", Severity: ProjectDiagnosticSeverity.Error });
        Assert.Contains(report.Findings, item => item is { Code: "KNE006", File: "engine/invalid.json", Severity: ProjectDiagnosticSeverity.Error });
        Assert.Contains(report.Findings, item => item is { Code: "KNE502", File: "missing.kneshader", Severity: ProjectDiagnosticSeverity.Error });
        Assert.Contains(report.Findings, item => item is { Code: "KNE503", File: "cycle.kneshader", BlockId: "cycle", Severity: ProjectDiagnosticSeverity.Error });
    }

    [Fact]
    public async Task Analyze_MediaAndPersistence_DistinguishMissingAssetsFromAdvisoryFormats()
    {
        using var fixture = new TempProject();
        foreach (string path in new[] { "oversize.png", "music.wav", "voice.ogg" }) fixture.Write(path, "");
        var bitmap = BitmapSource.Create(4097, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4097 * 4], 4097 * 4);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(Path.Combine(fixture.ProjectPath, "oversize.png"))) png.Save(stream);
        fixture.Write("game/scenes/main.krl", """
            function main()
                background('oversize.png')
                play_music('music.wav')
                play_sound('voice.ogg')
                show_character('absent.png')
                persistent_set('written_only', 1)
                persistent_set('used', 1)
                persistent_get('used')
                d(nil, 'hello')
            end
            """);

        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Contains(result.Findings, item => item is { Code: "KNE325", Line: 2, Severity: ProjectDiagnosticSeverity.Warning });
        Assert.Contains(result.Findings, item => item is { Code: "KNE704", Line: 3, Severity: ProjectDiagnosticSeverity.Information });
        Assert.Contains(result.Findings, item => item is { Code: "KNE321", Line: 4, Severity: ProjectDiagnosticSeverity.Warning });
        Assert.Contains(result.Findings, item => item is { Code: "KNE302", Line: 5, Severity: ProjectDiagnosticSeverity.Error });
        Assert.Equal(6, Assert.Single(result.Findings, item => item.Code == "KNE322").Line);
    }

    [Theory]
    [InlineData(ScriptNodeKind.Choice, 4)]
    [InlineData(ScriptNodeKind.Choice, 5)]
    [InlineData(ScriptNodeKind.TimedChoice, 4)]
    [InlineData(ScriptNodeKind.TimedChoice, 5)]
    public async Task Analyze_ChoiceReportsBlankLabelsAsInformation_AndWarnsAtFiveAnswers(ScriptNodeKind kind, int count)
    {
        using var fixture = new TempProject();
        var graph = VisualScript.Create();
        graph.FunctionName = "choose";
        var choice = graph.Nodes[1];
        choice.Kind = kind;
        choice.Next = null;
        choice.Options = Enumerable.Range(0, count)
            .Select(index => new ScriptOption { Text = index == 0 ? " " : "Ответ " + index, Target = "end" }).ToList();
        const string scene = "game/scenes/choose.knegraph";
        fixture.Write(scene, graph.Serialize());
        fixture.Write("game/scenes/main.krl", "function main() call(choose) end");

        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Equal(0, result.ErrorCount);
        var blank = Assert.Single(result.Findings, finding => finding.Code == "KNE309");
        Assert.Equal((ProjectDiagnosticSeverity.Information, scene, choice.Id, "Оставлен пустой вариант ответа"),
            (blank.Severity, blank.File, blank.BlockId, blank.Message));
        if (count < 5) Assert.DoesNotContain(result.Findings, finding => finding.Code == "KNE310");
        else
        {
            var crowded = Assert.Single(result.Findings, finding => finding.Code == "KNE310");
            Assert.Equal((ProjectDiagnosticSeverity.Warning, scene, choice.Id), (crowded.Severity, crowded.File, crowded.BlockId));
        }
    }

    [Fact]
    public async Task Analyze_NewProject_HasNoErrors_AndDoesNotWriteRegistryOrSources()
    {
        using var fixture = new TempProject();
        string main = Path.Combine(fixture.ProjectPath, "game/scenes/main.krl");
        string original = await File.ReadAllTextAsync(main);
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Equal(0, result.ErrorCount);
        Assert.Equal("Новелла с пробелами", result.ProjectName);
        Assert.Equal(original, await File.ReadAllTextAsync(main));
        Assert.False(File.Exists(Path.Combine(fixture.ProjectPath, "engine/frame-ids.json")));
        Assert.False(Directory.Exists(Path.Combine(fixture.ProjectPath, "reports")));
    }

    [Fact]
    public async Task Analyze_CompilesButNeverExecutesTopLevelProjectCode()
    {
        using var fixture = new TempProject();
        string marker = Path.Combine(fixture.ProjectPath, "MUST-NOT-EXIST.txt").Replace('\\', '/');
        fixture.Write("danger.lua", "local file = io.open('" + marker + "', 'w'); file:write('executed'); file:close()\nerror('PROJECT WAS EXECUTED')\nwhile true do end");
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.False(File.Exists(marker));
        Assert.Equal(0, result.ErrorCount);
        Assert.Contains(result.Findings, f => f.Code == "KNE401" && f.File == "danger.lua" && f.Line == 3);
        Assert.DoesNotContain(result.Findings, f => f.Message.Contains("PROJECT WAS EXECUTED", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Analyze_AccumulatesSyntaxErrorsAcrossFiles_EvenWithInvalidConfigurationAndMissingMain()
    {
        using var fixture = new TempProject();
        fixture.Write("project.json", "{\n invalid");
        fixture.Write("game/scenes/main.krl", "function helper()\n local broken = )\nend");
        fixture.Write("another.lua", "local other = )");
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Contains(result.Findings, f => f.Code == "KNE003" && f.File == "project.json" && f.Line == 2);
        Assert.Contains(result.Findings, f => f.Code == "KNE100" && f.File == "game/scenes/main.krl" && f.Line == 2);
        Assert.Contains(result.Findings, f => f.Code == "KNE100" && f.File == "another.lua" && f.Line == 1);
        Assert.Contains(result.Findings, f => f.Code == "KNE200");
        Assert.True(result.ErrorCount >= 4);
    }

    [Fact]
    public async Task Analyze_DuplicateGlobalFunctions_ReportsEveryDeclarationAndStillChecksOtherSources()
    {
        using var fixture = new TempProject();
        fixture.Write("other.krl", "function main() end\nfunction helper() end");
        fixture.Write("third.lua", "function helper() end\nfunction broken( end");
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Equal(2, result.Findings.Count(f => f.Code == "KNE201"));
        Assert.Equal(2, result.Findings.Count(f => f.Code == "KNE202"));
        Assert.Contains(result.Findings, f => f.Code == "KNE100" && f.File == "third.lua");
    }

    [Fact]
    public async Task Analyze_LocalMain_IsNotAValidEntryPoint()
    {
        using var fixture = new TempProject();
        fixture.Write("game/scenes/main.krl", "local function main() d(nil, 'local') end");
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Contains(result.Findings, f => f.Code == "KNE200");
        Assert.DoesNotContain(result.Findings, f => f.Code == "KNE100");
    }

    [Fact]
    public async Task Analyze_LiteralResources_UseRealLinesAndIgnoreCommentsStringsMethodsAndDynamicExpressions()
    {
        using var fixture = new TempProject();
        fixture.Write("game/scenes/main.krl", """
            -- background('fake-comment.png')
            local quoted = "show_character('fake-string.png')"
            local long = [=[ background('fake-long.png') ]=]
            function main()
                object.background('fake-method.png')
                background('game/backgrounds/missing.png')
                show_character(path .. '.png')
                play_music(dynamicPath)
                background(nil)
                d(nil, 'narration')
            end
            """);
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        var missing = Assert.Single(result.Findings, f => f.Code == "KNE302");
        Assert.Equal("game/scenes/main.krl", missing.File);
        Assert.Equal(6, missing.Line);
        Assert.Contains("missing.png", missing.Message);
        Assert.NotNull(missing.Frame);
        Assert.DoesNotContain(result.Findings, f => f.Code == "KNE303");
    }

    [Fact]
    public async Task Analyze_ExistingAndLongStringResourcePaths_AreResolvedInsideProject()
    {
        using var fixture = new TempProject();
        fixture.Write("game/backgrounds/real.png", "placeholder");
        fixture.Write("game/scenes/main.krl", "function main()\n background([=[game/backgrounds/real.png]=])\n play_sound([[game/audio/missing.wav]])\nend");
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        var missing = Assert.Single(result.Findings, f => f.Code == "KNE302");
        Assert.Equal(3, missing.Line);
        Assert.Contains("game/audio/missing.wav", missing.Message);
    }

    [Fact]
    public async Task Analyze_PathEscape_IsAnError_AndRequiredNilIsOnlyAWarning()
    {
        using var fixture = new TempProject();
        fixture.Write("game/scenes/main.krl", "function main()\n background('../outside.png')\n show_character(nil)\n d(nil, nil)\nend");
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Contains(result.Findings, f => f.Code == "KNE204" && f.Line == 2 && f.Severity == ProjectDiagnosticSeverity.Error);
        Assert.Equal(new int?[] { 3, 4 }, result.Findings.Where(f => f.Code == "KNE303").Select(f => f.Line));
        Assert.All(result.Findings.Where(f => f.Code == "KNE303"), f => Assert.Equal(ProjectDiagnosticSeverity.Warning, f.Severity));
    }

    [Fact]
    public async Task Analyze_NilInLaterRequiredArgument_IsDetectedAfterNestedExpressions_OptionalNarratorIsAllowed()
    {
        using var fixture = new TempProject();
        fixture.Write("game/scenes/main.krl", "function main()\n set_window_size(math.max(640, 800), nil)\n d(nil, 'allowed')\n d(get_speaker(1, 2), nil)\nend");
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Equal(new int?[] { 2, 4 }, result.Findings.Where(f => f.Code == "KNE303").Select(f => f.Line));
        Assert.All(result.Findings.Where(f => f.Code == "KNE303"), f => Assert.Contains("аргументе 2", f.Message));
    }

    [Fact]
    public async Task Analyze_LocalApiShadowAndParameterTransitionTarget_DoNotProduceInventedMissingFilesOrFunctions()
    {
        using var fixture = new TempProject();
        fixture.Write("game/scenes/main.krl", "local function background(value) return value end\nfunction main() background('../not-a-resource.png'); d(nil, 'ok') end\nfunction helper(target) call(target) end");
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.DoesNotContain(result.Findings, f => f.Code is "KNE204" or "KNE302" or "KNE203");
        Assert.Equal(0, result.ErrorCount);
    }

    [Fact]
    public async Task Analyze_ChoiceWarnsForNilOptionsButAllowsNilPrompt()
    {
        using var fixture = new TempProject();
        fixture.Write("game/scenes/main.krl", "function main()\n choice(nil, {'one'})\n choice('prompt', nil)\nend");
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        var diagnostic = Assert.Single(result.Findings, finding => finding.Code == "KNE303");
        Assert.Equal(3, diagnostic.Line);
        Assert.Contains("аргументе 2", diagnostic.Message);
        Assert.Contains("choice", diagnostic.Message);
        Assert.Equal(ProjectDiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal(0, result.ErrorCount);
    }

    [Fact]
    public async Task Analyze_GotoAndCallNames_AreCheckedWithoutConfusingNativeGotoOrAssignedDynamicTargets()
    {
        using var fixture = new TempProject();
        fixture.Write("game/scenes/main.krl", """
            function main()
                local target = known
                call(target)
                call(known)
                goto(missing)
                call("other_missing")
                goto native
                ::native::
                d(nil, 'ok')
            end
            function known() d(nil, 'known') end
            """);
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Equal(new int?[] { 5, 6 }, result.Findings.Where(f => f.Code == "KNE203").Select(f => f.Line));
        Assert.DoesNotContain(result.Findings, f => f.Code == "KNE100");
    }

    [Fact]
    public async Task Analyze_EmptyFunctionsAndUnboundedLoops_AreConservativeWarnings()
    {
        using var fixture = new TempProject();
        fixture.Write("game/scenes/main.krl", """
            function main()
                while false do end
                while counter < limit do counter = counter + 1 end
                while true do d(nil, 'yield') end
            end
            function empty() -- only a comment
            end
            """);
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        var loop = Assert.Single(result.Findings, f => f.Code == "KNE401");
        Assert.Equal(3, loop.Line);
        Assert.Equal(ProjectDiagnosticSeverity.Warning, loop.Severity);
        Assert.Contains(result.Findings, f => f.Code == "KNE301" && f.Line == 6);
        Assert.DoesNotContain(result.Findings, f => f.Code == "KNE100");
    }

    [Fact]
    public async Task Analyze_RecursiveDirectAndCoroutineCallsWithoutYield_AreWarnings()
    {
        using var fixture = new TempProject();
        fixture.Write("game/scenes/main.krl", "function main() d(nil, 'entry') end\nfunction alpha() beta() end\nfunction beta() call(alpha) end\nfunction safe() d(nil, 'yield'); safe() end");
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Equal(new int?[] { 2, 3 }, result.Findings.Where(f => f.Code == "KNE402").Select(f => f.Line));
        Assert.All(result.Findings.Where(f => f.Code == "KNE402"), f => Assert.Equal(ProjectDiagnosticSeverity.Warning, f.Severity));
    }

    [Fact]
    public async Task Analyze_DraftGraph_AccumulatesDanglingOutputsUnreachableBlocksResourcesAndTargets()
    {
        using var fixture = new TempProject();
        var graph = VisualScript.Create(); graph.FunctionName = "draft";
        graph.Nodes.Single(n => n.Id == "start").Next = "missing";
        graph.Nodes.Add(new() { Id = "character", Kind = ScriptNodeKind.Character, Path = "game/characters/absent.png", Next = "end" });
        graph.Nodes.Add(new() { Id = "call", Kind = ScriptNodeKind.CallScene, Path = "absent", Next = "end" });
        fixture.Write("draft.knegraph", graph.Serialize());
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Contains(result.Findings, f => f.Code == "KNE103" && f.BlockId == "start");
        Assert.Equal(4, result.Findings.Count(f => f.Code == "KNE304" && f.File == "draft.knegraph"));
        Assert.Contains(result.Findings, f => f.Code == "KNE302" && f.BlockId == "character");
        Assert.Contains(result.Findings, f => f.Code == "KNE203" && f.BlockId == "call");
        Assert.All(result.Findings.Where(f => f.BlockId != null), f => Assert.NotNull(f.Frame));
    }

    [Fact]
    public async Task Analyze_CountsAuthoredContentAndReportsDiagnosticsBySeverity()
    {
        using var fixture = new TempProject();
        fixture.Write("game/scenes/main.krl", """
            function main()
                state.used = 1
                state.unused = 2
                d("Мира", "{b}Два слова{/b} {used}")
                goto_scene("linked")
                enable_console()
                read_text_file("README.txt")
            end
            """);
        var linked = VisualScript.Create();
        linked.FunctionName = "linked";
        var dialogue = linked.Nodes.Single(node => node.Kind == ScriptNodeKind.Dialogue);
        dialogue.Kind = ScriptNodeKind.ReverseDialogue;
        dialogue.Text = "{w=0.5}";
        dialogue.Speaker = "Мира";
        fixture.Write("game/scenes/linked.knegraph", linked.Serialize());
        fixture.Write("game/scenes/unused.krl", "function unused_scene() end");
        var module = VisualLua.ParseSource("local answer = 42\nreturn answer");
        fixture.Write("game/scripts/helper.vlua", module.Serialize());
        var graphics = new ProjectPerformanceSettings { RenderProxy = "skia" };
        graphics.Graphics.MsaaSamples = 4;
        await PerformanceSettingsStore.SaveProjectAsync(fixture.ProjectPath, graphics);

        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Equal(0, result.ErrorCount);
        Assert.Equal(1, result.InformationCount);
        Assert.Equal(new ProjectAnalysisStatistics(2, 2, 1, linked.Nodes.Count, 9,
            File.ReadLines(Path.Combine(fixture.ProjectPath, ProjectDiagnosticsTemplate.CodePath)).Count(), module.Nodes.Count), result.Statistics);
        Assert.Contains(result.Findings, finding => finding.Code == "KNE305" && finding.BlockId == dialogue.Id);
        Assert.Contains(result.Findings, finding => finding.Code == "KNE306" && finding.Severity == ProjectDiagnosticSeverity.Warning);
        Assert.Contains(result.Findings, finding => finding.Code == "KNE307" && finding.File.EndsWith("unused.krl"));
        Assert.DoesNotContain(result.Findings, finding => finding.Code == "KNE307" && finding.File.EndsWith("linked.knegraph"));
        var variable = Assert.Single(result.Findings, finding => finding.Code == "KNE308");
        Assert.Contains("state.unused", variable.Message);
        Assert.Contains(result.Findings, finding => finding.Code == "KNE601" && finding.Severity == ProjectDiagnosticSeverity.Information);
        Assert.Contains(result.Findings, finding => finding.Code == "KNE602" && finding.Severity == ProjectDiagnosticSeverity.Warning);
    }

    [Fact]
    public async Task Analyze_ComputedLookupSuppressesUnusedWarnings()
    {
        using var fixture = new TempProject();
        fixture.Write("game/scenes/main.krl", """
            function main()
                state.value = 3
                print(state[get_key()])
                goto_scene(get_scene())
            end
            function chapter() end
            """);
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Equal(0, result.ErrorCount);
        Assert.DoesNotContain(result.Findings, finding => finding.Code is "KNE307" or "KNE308");
    }

    [Fact]
    public async Task Analyze_InvalidGraphAndEngineJson_DoNotPreventOtherDiagnostics()
    {
        using var fixture = new TempProject();
        fixture.Write("bad.knegraph", "{\n\"Nodes\": null }");
        fixture.Write("engine/theme.json", "{\n invalid }");
        fixture.Write("bad.lua", "local value = )");
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Contains(result.Findings, f => f.Code == "KNE006" && f.File == "bad.knegraph");
        Assert.Contains(result.Findings, f => f.Code == "KNE006" && f.File == "engine/theme.json" && f.Line == 2);
        Assert.Contains(result.Findings, f => f.Code == "KNE100" && f.File == "bad.lua");
    }

    [Fact]
    public async Task Analyze_InvalidFrameRegistry_IsReportedWithoutLosingSourceDiagnostics()
    {
        using var fixture = new TempProject();
        fixture.Write("engine/frame-ids.json", "{\"Version\":99,\"Entries\":[]}");
        fixture.Write("missing.lua", "function helper() background('no.png') end");
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Contains(result.Findings, f => f.Code == "KNE008" && f.File == "engine/frame-ids.json");
        Assert.Contains(result.Findings, f => f.Code == "KNE302" && f.File == "missing.lua");
    }

    [Fact]
    public async Task Analyze_OversizedSource_IsReportedAndOtherFilesStillCompile()
    {
        using var fixture = new TempProject();
        fixture.Write("large.lua", new string(' ', 8 * 1024 * 1024 + 1));
        fixture.Write("bad.lua", "function (");
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Contains(result.Findings, f => f.Code == "KNE004" && f.File == "large.lua");
        Assert.Contains(result.Findings, f => f.Code == "KNE100" && f.File == "bad.lua");
    }

    [Fact]
    public async Task Analyze_PreCancelled_DoesNotProduceFilesOrStartWork()
    {
        using var fixture = new TempProject();
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath, cancellation.Token));
        Assert.False(Directory.Exists(Path.Combine(fixture.ProjectPath, "reports")));
        Assert.False(File.Exists(Path.Combine(fixture.ProjectPath, "engine/frame-ids.json")));
    }

    [Fact]
    public async Task SaveReport_IsUniqueUtf8Text_WithCountsLocationsFrameIdsAndHeuristicLimitations_AndDoesNotRescanItself()
    {
        using var fixture = new TempProject();
        fixture.Write("game/scenes/main.krl", "function main()\n background('missing.png')\nend");
        var result = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        string first = await ProjectAnalyzer.SaveReportAsync(fixture.ProjectPath, result);
        string second = await ProjectAnalyzer.SaveReportAsync(fixture.ProjectPath, result);
        Assert.NotEqual(first, second);
        Assert.StartsWith(Path.Combine(fixture.ProjectPath, "reports") + Path.DirectorySeparatorChar, first, StringComparison.OrdinalIgnoreCase);
        string report = await File.ReadAllTextAsync(first);
        Assert.Equal(report, await File.ReadAllTextAsync(second));
        Assert.Contains("Новелла с пробелами", report);
        Assert.Contains("Ошибок: 1, предупреждений: 0, сообщений: 0", report);
        Assert.Contains("game/scenes/main.krl:2", report);
        Assert.Contains("фрейм сцены", report);
        Assert.Contains("Сценарии не запускались", report);
        Assert.Contains("Динамические пути", report);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(first)!, "*.tmp"));
        var after = await ProjectAnalyzer.AnalyzeAsync(fixture.ProjectPath);
        Assert.Equal(result.Findings, after.Findings);
    }

    [Fact]
    public async Task SaveReport_PreCancelled_DoesNotCreateReportDirectory()
    {
        using var fixture = new TempProject();
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        var result = new ProjectAnalysisResult("test", DateTimeOffset.Now, []);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ProjectAnalyzer.SaveReportAsync(fixture.ProjectPath, result, cancellation.Token));
        Assert.False(Directory.Exists(Path.Combine(fixture.ProjectPath, "reports")));
    }
}
