// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using KNE.Tests.Compatibility;
using Xunit;

namespace KNE.Tests.Phase2;

public sealed class GraphBaselineTests
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    internal static string DirectoryPath
    {
        get
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "KNE.Tests.csproj")))
                    return Path.Combine(dir.FullName, "Phase2");
            throw new DirectoryNotFoundException("Missing KNE.Tests checkout.");
        }
    }

    internal static string Input(string name) => File.ReadAllText(Path.Combine(DirectoryPath, "Inputs", name));
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private readonly SortedDictionary<string, string> files = new(StringComparer.Ordinal);

    private void Json(string file, object data) => files.Add(file + ".json", JsonSerializer.Serialize(data, Options));

    [Fact]
    public async Task OriginalGraphPipeline()
    {
        // Fix formatting without changing the OS language or the configuration of a user's project.
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        foreach (string id in new[] { "A", "B", "C", "D", "E" })
        {
            using var copy = new CompatibilityProject(id);
            var project = await copy.LoadAsync();
            var scripts = GameScripts.Load(project);
            var frames = FrameCatalog.Load(project, scripts);
            Json(id + ".catalog", new
            {
                scripts.Main, scripts.Functions,
                Initialization = scripts.Initialization.Select(s => new { s.Path, s.Priority }),
                frames.Entries
            });
            foreach (var script in scripts.Files.Where(s => s.Graph != null))
            {
                Graph(id, script.Graph!);
                Assert.Equal(files[id + ".run.lua"], scripts.GraphSource(script, false));
                Assert.Equal(files[id + ".preview.lua"], scripts.GraphSource(script, true));
            }
            await Analyze(id, copy.Root);
        }

        await Scenes();
        await Lua();
        await Shaders();
        await Diagnostics();

        // Include all inputs, even new files. CompatibilityProject independently checks A–E.
        var inputs = Directory.EnumerateFiles(Path.Combine(DirectoryPath, "Inputs"))
            .Append(Path.Combine(DirectoryPath, "../Compatibility/SHA256SUMS"))
            .OrderBy(Path.GetFileName, StringComparer.Ordinal);
        files.Add("inputs.sha256", string.Join("\n", inputs.Select(path =>
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) + "  " + Path.GetFileName(path))) + "\n");

        // Recording is opt-in and writes a new temporary directory only. Never update tracked
        // expectations on a failing test, and never accept a generated result as the oracle.
        if (Environment.GetEnvironmentVariable("KNE_PHASE2_CAPTURE") == "1")
        {
            var output = Directory.CreateTempSubdirectory("kne-phase2-");
            foreach (var pair in files) File.WriteAllText(Path.Combine(output.FullName, pair.Key), pair.Value);
            Console.WriteLine("Review captured files in " + output.FullName);
        }

        string expected = Path.Combine(DirectoryPath, "Expected");
        Assert.Equal(files.Keys, Directory.GetFiles(expected).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        foreach (var (file, actual) in files)
            Compare(file, Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(expected, file))), actual);

        if (Environment.GetEnvironmentVariable("KNE_PHASE2_MEASURE") == "1")
            await GraphMeasurements.RunAsync();
    }

    [Theory]
    [InlineData("timed.document.json", "\"Target\": \"empty\"", "\"Target\": \"line\"")]
    [InlineData("timed.preview.lua", "kne_editor_node(\"ask\")", "\nkne_editor_node(\"ask\")")]
    [InlineData("diagnostics.analysis.json", "\"Severity\": \"Information\"", "\"Severity\": \"Warning\"")]
    public void ComparisonRejectsChangedPortMarkerOrSeverity(string file, string before, string after)
    {
        var saved = File.ReadAllText(Path.Combine(DirectoryPath, "Expected", file));
        int index = saved.IndexOf(before, StringComparison.Ordinal);
        Assert.True(index >= 0);
        string changed = saved.Remove(index, before.Length).Insert(index, after);
        var failure = Assert.Throws<Xunit.Sdk.FailException>(() => Compare(file, saved, changed));
        Assert.StartsWith(file + ":", failure.Message);
    }

    private static void Compare(string file, string expected, string actual)
    {
        if (expected == actual) return;
        int offset = 0;
        while (offset < Math.Min(expected.Length, actual.Length) && expected[offset] == actual[offset]) offset++;
        int line = expected.AsSpan(0, offset).Count('\n') + 1;
        string Fragment(string s) => s.Substring(offset, Math.Min(96, s.Length - offset));
        Assert.Fail($"{file}:{line} (offset {offset}) expected [{Fragment(expected)}], got [{Fragment(actual)}]");
    }

    private void Document(string name, VisualScript graph)
    {
        var canonical = graph.Serialize();
        Assert.Equal(canonical, VisualScript.Parse(canonical).Serialize());
        // D has 203 nodes. Keep its exact canonical digest and the actual generated code and frames.
        if (name == "D") files.Add("D.document.sha256", Hash(canonical));
        else files.Add(name + ".document.json", canonical);
    }

    private void Graph(string name, VisualScript graph)
    {
        Document(name, graph);
        files.Add(name + ".run.lua", graph.Compile());
        files.Add(name + ".preview.lua", graph.Compile(editorPreview: true));
        files.Add(name + ".subsystem.lua", graph.Compile(subsystem: true));
    }

    private async Task Scenes()
    {
        using var copy = new CompatibilityProject("A");
        foreach (var name in new[] { "timed", "legacy", "commands", "plugin" })
        {
            string path = Path.Combine(copy.Root, name + ".knegraph");
            File.WriteAllText(path, Input(name + ".knegraph"));
            var document = await ScriptDocument.OpenAsync(copy.Root, path);
            Assert.False(document.IsDirty);
            Graph(name, document.Graph!);
            var target = Path.ChangeExtension(path, ".krl");
            await document.ExportAsync(target);
            files.Add(name + ".krl", File.ReadAllText(target));
            Assert.False(document.IsDirty);
        }

        var draft = VisualScript.Parse(Input("draft.knegraph"));
        Document("draft", draft);
        Json("errors", new
        {
            Compile = Assert.Throws<InvalidDataException>(() => draft.Compile()).Message,
            Duplicate = Assert.Throws<InvalidDataException>(() => VisualScript.Parse(Input("invalid.knegraph"))).Message,
            Version = Assert.Throws<InvalidDataException>(() => VisualScript.Parse("""{"Version":2}""")).Message
        });
    }

    private async Task Lua()
    {
        using var copy = new CompatibilityProject("A");
        foreach (var name in new[] { "source", "unclosed" })
        {
            string path = Path.Combine(copy.Root, name + ".lua");
            string source = Input(name + ".lua").ReplaceLineEndings("\r\n");
            File.WriteAllText(path, source, new UTF8Encoding(true));
            var original = File.ReadAllBytes(path);
            var document = await ScriptDocument.OpenAsync(copy.Root, path);
            var converted = await document.ConvertLuaAsync();
            var visual = await ScriptDocument.OpenAsync(copy.Root, converted);
            var graph = visual.Graph!;
            var lines = new Dictionary<string, int>();
            files.Add(name + ".lua", VisualLua.Compile(graph, lines));
            // Import allocates fresh IDs. Replace only IDs allocated in this import, preserving
            // their references, relative order and line numbers. Saved IDs must survive verbatim.
            var canonical = graph.Serialize();
            Assert.Equal(canonical, VisualScript.Parse(canonical).Serialize());
            for (int i = 0; i < graph.Nodes.Count; ++i)
            {
                var node = graph.Nodes[i];
                if (Guid.TryParseExact(node.Id, "N", out _))
                    canonical = canonical.Replace(node.Id, $"generated-{i}", StringComparison.Ordinal);
            }
            files.Add(name + ".vlua", canonical);
            Json(name + ".lines", graph.Nodes.Select(n => new { n.Kind, Line = lines.GetValueOrDefault(n.Id) }));
            await visual.ConvertLuaAsync();
            Assert.Equal(original, File.ReadAllBytes(path));
        }
    }

    private async Task Shaders()
    {
        using var copy = new CompatibilityProject("C");
        foreach (string name in new[] { "negative", "nested", "animated", "identity", "loop" })
        {
            string path = Path.Combine(copy.Root, "game", name + ".kneshader");
            if (name != "negative") File.WriteAllText(path, Input(name + ".kneshader"));
            var graph = (await ScriptDocument.OpenAsync(copy.Root, path)).Graph!;
            Document(name, graph);
            if (name == "loop")
            {
                var error = Assert.Throws<InvalidDataException>(() => ShaderGraphCompiler.Compile(graph, copy.Root, path));
                files.Add("loop.error.txt", error.Message);
                continue;
            }

            var shader = ShaderGraphCompiler.Compile(graph, copy.Root, path);
            files.Add(name + ".glsl", shader.Glsl);
            Json(name + ".metadata", new
            {
                shader.Target, shader.Screen, shader.Animated, shader.IsIdentity, shader.Parameters, shader.ActivationScript
            });
            Assert.False(string.IsNullOrWhiteSpace(shader.ToHlsl()));
        }
    }

    private async Task Analyze(string name, string root)
    {
        var report = await ProjectAnalyzer.AnalyzeAsync(root) with { OccurredAt = DateTimeOffset.UnixEpoch };
        Json(name + ".analysis", new
        {
            report.ProjectName, report.Findings, report.Statistics, report.ErrorCount, report.WarningCount,
            report.InformationCount, report.RequiresBuildConfirmation, Text = report.ToText()
        });
    }

    private async Task Diagnostics()
    {
        using var copy = new CompatibilityProject("A");
        foreach (var file in new[] { "timed.knegraph", "draft.knegraph", "invalid.knegraph", "loop.kneshader",
            "invalid.lua", "findings.knegraph", "control.krl", "issues.krl" })
            File.WriteAllText(Path.Combine(copy.Root, "game", file), Input(file));
        Directory.CreateDirectory(Path.Combine(copy.Root, "engine"));
        File.WriteAllText(Path.Combine(copy.Root, "engine", "broken.json"), "{");
        File.WriteAllText(Path.Combine(copy.Root, "game", "broken.png"), "invalid");
        using var api = new PluginApi(copy.Root, isEditor: true);
        var previous = PluginCatalog.Current;
        try
        {
            PluginCatalog.Current = api;
            api.RegisterValidator(graph => [new("Phase 2 validator", graph.Nodes[0].Id)]);
            api.RegisterValidator(_ => throw new InvalidOperationException("Phase 2 rejected"));
            await Analyze("diagnostics", copy.Root);
            Json("navigation", await SceneNavigationIndex.BuildAsync(await copy.LoadAsync()));
        }
        finally { PluginCatalog.Current = previous; }
    }
}
