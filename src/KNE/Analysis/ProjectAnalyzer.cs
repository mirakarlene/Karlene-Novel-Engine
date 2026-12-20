// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using static KNE.LuaAnalysisSyntax;

namespace KNE;

public enum ProjectDiagnosticSeverity { Warning, Error, Information }

public sealed record ProjectDiagnostic(ProjectDiagnosticSeverity Severity, string Code, string File, int? Line,
    string Message, string? BlockId = null, FrameIdentity? Frame = null);

public sealed record ProjectAnalysisResult(string ProjectName, DateTimeOffset OccurredAt, IReadOnlyList<ProjectDiagnostic> Findings)
{
    public ProjectAnalysisStatistics Statistics { get; init; } = new();
    public int ErrorCount => Findings.Count(f => f.Severity == ProjectDiagnosticSeverity.Error);
    public int WarningCount => Findings.Count(f => f.Severity == ProjectDiagnosticSeverity.Warning);
    public int InformationCount => Findings.Count(f => f.Severity == ProjectDiagnosticSeverity.Information);
    internal bool RequiresBuildConfirmation => ErrorCount + WarningCount > 0;

    public string ToText()
    {
        var text = new StringBuilder("Анализ проекта KNE\nПроект: ").Append(ProjectName)
            .Append("\nВремя: ").Append(OccurredAt.ToString("O", CultureInfo.InvariantCulture))
            .Append("\nОшибок: ").Append(ErrorCount).Append(", предупреждений: ").Append(WarningCount)
            .Append(", сообщений: ").Append(InformationCount)
            .Append("\nРеплик: ").Append(Statistics.Dialogues).Append(", слов в репликах: ").Append(Statistics.DialogueWords)
            .Append(", персонажей: ").Append(Statistics.Characters)
            .Append("\nБлоков .knegraph и .kneshader: ").Append(Statistics.ScenarioBlocks)
            .Append(", строк .krl: ").Append(Statistics.KrlLines)
            .Append(", строк .lua: ").Append(Statistics.LuaLines)
            .Append(", блоков .vlua: ").Append(Statistics.VisualLuaBlocks)
            .Append("\n\nСценарии не запускались. Предупреждения — статические эвристики, а не доказательство ошибки.\n")
            .Append("Динамические пути, вычисляемые переходы и значения переменных требуют проверки в игре.\n\n");
        foreach (var item in Findings)
            text.Append(item.Severity switch
                {
                    ProjectDiagnosticSeverity.Error => "ОШИБКА ",
                    ProjectDiagnosticSeverity.Warning => "ПРЕДУПРЕЖДЕНИЕ ",
                    _ => "СООБЩЕНИЕ "
                })
                .Append(item.Code).Append(" | ").Append(item.File)
                .Append(item.Line is { } number ? ":" + number.ToString(CultureInfo.InvariantCulture) : "")
                .Append(item.BlockId is { } block ? " | блок " + block : "")
                .Append(item.Frame is { } frame ? " | фрейм сцены " + frame.SceneFrameId + ", игры " + frame.GlobalFrameId : "")
                .Append(" | ").AppendLine(item.Message);
        if (Findings.Count == 0) text.AppendLine("Статические проверки не обнаружили проблем.");
        return text.ToString();
    }
}

public sealed record ProjectAnalysisStatistics(int Dialogues = 0, int DialogueWords = 0, int Characters = 0,
    int ScenarioBlocks = 0, int KrlLines = 0, int LuaLines = 0, int VisualLuaBlocks = 0);

/// <summary>Static diagnostics over saved sources; game scripts are not executed. Registered extension validators run trusted plugin code.</summary>
public static partial class ProjectAnalyzer
{
    private sealed record Reference(string Name, string Path, int Line, string? Block = null, bool Identifier = false);

    internal static async Task<ProjectAnalysisResult> AnalyzeInputsAsync(IAnalysisInput input, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var findings = new List<ProjectDiagnostic>();
        var scripts = new ScriptIndex();
        var functions = scripts.Functions;
        var references = scripts.References;
        var graphSources = new Dictionary<string, (VisualScript Graph, HashSet<string> Reachable)>(StringComparer.OrdinalIgnoreCase);
        var variables = new VariableAnalysis();
        var narrative = new NarrativeAnalysis(findings, variables);
        var assets = new AssetAnalysis(input, findings);
        var shaderLayers = new Dictionary<string, (string Target, string Screen)>(StringComparer.OrdinalIgnoreCase);
        int scenarioBlocks = 0, krlLines = 0, luaLines = 0, visualLuaBlocks = 0;
        string projectName = input.Name;
        ProjectConfiguration? configuration = null;
        void Add(string code, string path, int? line, string message, ProjectDiagnosticSeverity severity = ProjectDiagnosticSeverity.Error, string? block = null)
            => findings.Add(new(severity, code, path, line, message, block));

        foreach (string warning in input.Warnings) Add("KNE001", "project.json", null, warning, ProjectDiagnosticSeverity.Warning);
        try
        {
            configuration = await input.ReadConfigurationAsync(token).ConfigureAwait(false);
            projectName = configuration.DisplayName(projectName);
            narrative.EnglishDefault = configuration.Metadata?.DefaultLanguage is { } language &&
                (language.Equals("en", StringComparison.OrdinalIgnoreCase) || language.StartsWith("en-", StringComparison.OrdinalIgnoreCase));
            try { ProjectCompatibility.CheckEngineVersion(configuration); }
            catch (InvalidDataException error) { Add("KNE010", "project.json", null, error.Message); }
            foreach (string error in input.EntryErrors(configuration)) Add("KNE002", "project.json", null, error);
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidDataException or IOException or UnauthorizedAccessException)
        { Add("KNE003", "project.json", JsonLine(error), error.Message); }
        AnalyzeGraphics(input, findings);

        foreach (string path in input.Documents)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                string? text = await input.ReadAsync(path, token).ConfigureAwait(false);
                if (text == null) { Add("KNE004", path, null, "Файл превышает допустимые 8 МБ."); continue; }
                bool visualLuaSource = ScriptPaths.IsVisualLuaPath(path);
                if (visualLuaSource)
                {
                    var visualLua = VisualScript.Parse(text);
                    visualLuaBlocks += visualLua.Nodes.Count;
                    if (!visualLua.IsVisualLua) throw new InvalidDataException("Для .vlua нужна блок-схема Visual Lua.");
                    AnalyzeUnreachableBlocks(visualLua, path, findings);
                    text = visualLua.Compile();
                }
                else if (path.EndsWith(".krl", StringComparison.OrdinalIgnoreCase)) krlLines += CountLines(text);
                else if (path.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)) luaLines += CountLines(text);
                if (ScriptPaths.IsShaderPath(path))
                {
                    var visual = VisualScript.Parse(text);
                    scenarioBlocks += visual.Nodes.Count;
                    if (!CheckShaderTopology(visual, path, findings, token)) continue;
                    try
                    {
                        shaderLayers.Add(path, input.CheckShader(path, visual));
                        AnalyzeShaderReachability(visual, path, findings);
                    }
                    catch (Exception error) when (error is InvalidDataException or IOException or ArgumentException) { Add("KNE501", path, null, error.Message); }
                }
                else if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    using var json = JsonDocument.Parse(text);
                    if (json.RootElement.ValueKind is not JsonValueKind.Object) Add("KNE005", path, 1, "Конфигурация должна содержать JSON-объект.");
                    else if (path.Equals("engine/state.json", StringComparison.OrdinalIgnoreCase)) variables.Initialize(json.RootElement, project: true);
                    else if (path.Equals("engine/game.json", StringComparison.OrdinalIgnoreCase)) AnalyzeGameOptions(json.RootElement, path, findings);
                    else if (path.Equals("engine/scene-performance.json", StringComparison.OrdinalIgnoreCase) &&
                        json.RootElement.TryGetProperty("scenes", out var sceneSettings) && sceneSettings.ValueKind == JsonValueKind.Object)
                        foreach (var scene in sceneSettings.EnumerateObject())
                            if (scene.Value.ValueKind == JsonValueKind.Object && scene.Value.TryGetProperty("initial_state", out var state))
                                variables.Initialize(state);
                }
                else if (ScriptPaths.IsVisualPath(path))
                {
                    var visual = VisualScript.Parse(text);
                    scenarioBlocks += visual.Nodes.Count;
                    functions.Add(new(visual.FunctionName, path, 1, [], GraphTransfers(visual).ToArray()));
                    foreach (var node in visual.Nodes)
                    {
                        token.ThrowIfCancellationRequested();
                        narrative.ReadBlock(path, node);
                        AnalyzeSystemUse(SystemBlocks.All.GetValueOrDefault(node.Kind), path, null, node.Id, findings);
                        var assetKind = node.Kind switch
                        {
                            ScriptNodeKind.Background or ScriptNodeKind.Character => AssetKind.Image,
                            ScriptNodeKind.Music or ScriptNodeKind.Sound or ScriptNodeKind.Voice => AssetKind.Audio,
                            ScriptNodeKind.IncludeLua or ScriptNodeKind.IncludeCs or ScriptNodeKind.Script or ScriptNodeKind.Subsystem => AssetKind.Script,
                            _ => (AssetKind?)null
                        };
                        if (assetKind is { } kind && !string.IsNullOrWhiteSpace(node.Path)) assets.Check(kind, path, null, node.Path, node.Id);
                        if (node.Ui?.Texture is { Length: > 0 } texture) assets.Check(AssetKind.Image, path, null, texture, node.Id);
                        if (node.Kind is ScriptNodeKind.CallScene or ScriptNodeKind.GotoScene or ScriptNodeKind.ConditionalGoto)
                            references.Add(new(node.Path, path, 1, node.Id));
                    }
                    graphSources.Add(path, (visual, AnalyzeGraph(visual, path, findings)));
                    try
                    {
                        foreach (var item in input.Validate(visual))
                        {
                            token.ThrowIfCancellationRequested();
                            Add("KNEPLUGIN", path, null, item.Message,
                                item.IsError ? ProjectDiagnosticSeverity.Error : ProjectDiagnosticSeverity.Warning, item.NodeId);
                        }
                    }
                    catch (Exception error)
                    {
                        token.ThrowIfCancellationRequested();
                        Add("KNEPLUGIN", path, null, "Ошибка валидатора плагина: " + error.Message);
                    }

                    IReadOnlyDictionary<string, int>? lines = null;
                    try
                    {
                        // Only regular scenes have a node map. Preserve Compile's
                        // validation for documents with a mismatched graph kind.
                        var scene = visual.IsVisualLua || visual.IsShader ? null : visual.CompileScene();
                        lines = scene?.NodeLines;
                        variables.Read(Lex(scene?.Source ?? visual.Compile()), path, graph: true);
                    }
                    catch (InvalidDataException error) { Add("KNE101", path, null, error.Message); }
                    input.RecordGraph(path, visual, lines, token);
                }
                else
                {
                    string prepared;
                    try { prepared = LuaSource.Prepare(StartupScripts.Declaration(text).Source); }
                    catch (InvalidDataException error) { Add("KNE102", path, LuaSource.FirstExecutableLine(text), error.Message); prepared = LuaSource.Prepare(text); }
                    var source = new Source(path, Lex(text));
                    narrative.ReadSource(source, visualLuaSource);
                    variables.Read(source.Tokens, path, generatedCode: visualLuaSource);
                    scripts.Read(source, text, prepared, findings, token);
                    AnalyzeCalls(assets, source, references, findings);
                    AnalyzeLoops(source, findings);
                    input.RecordCode(path, prepared, token);
                    try
                    {
                        var result = await input.CheckSyntaxAsync(prepared, token).ConfigureAwait(false);
                        if (result.Error != null) Add("KNE100", source.Path, result.Line, result.Error);
                    }
                    catch (Exception error) when (error is IOException or InvalidDataException or JsonException)
                    { Add("KNE007", source.Path, null, "Проверка синтаксиса не завершена: " + error.Message); }
                }
            }
            catch (Exception error) when (error is JsonException or InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
            { Add("KNE006", path, JsonLine(error), error.Message); }
        }

        token.ThrowIfCancellationRequested();
        var mains = functions.Where(f => f.Name == "main").ToArray();
        if (mains.Length == 0) Add("KNE200", "project.json", null, "Нужна ровно одна глобальная функция main(); ни одной не найдено.");
        foreach (var group in functions.GroupBy(f => f.Name, StringComparer.Ordinal).Where(g => g.Count() > 1))
            foreach (var declaration in group)
                Add(group.Key == "main" ? "KNE201" : "KNE202", declaration.Path, declaration.Line,
                    "Повторное глобальное имя функции " + group.Key + "(): " + string.Join(", ", group.Select(f => f.Path + ":" + f.Line)));
        var names = functions.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var reference in references)
            if (!names.Contains(reference.Name) && !(reference.Identifier && scripts.Assigned.Contains(reference.Name)))
                Add("KNE203", reference.Path, reference.Line, "Не найдена глобальная функция перехода: " + reference.Name + "().", block: reference.Block);
        if (configuration != null && mains.Length == 1)
            AnalyzeSceneReachability(configuration.EntryPoints, scripts, graphSources, findings, token);
        AnalyzeProjectRules(graphSources, scripts, shaderLayers, variables, findings, token);
        variables.AddFindings(findings);
        AnalyzeRecursion(functions, findings, token);
        token.ThrowIfCancellationRequested();
        return new(projectName, DateTimeOffset.Now, OrderFindings(findings))
        {
            Statistics = new(narrative.Dialogues, narrative.Words, narrative.CharacterCount,
                scenarioBlocks, krlLines, luaLines, visualLuaBlocks)
        };
    }

    private static ProjectDiagnostic[] OrderFindings(IEnumerable<ProjectDiagnostic> findings) =>
        findings.OrderBy(f => f.File, StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.Line ?? 0).ThenBy(f => f.Code, StringComparer.Ordinal).ToArray();

    private static int? JsonLine(Exception error) => error is JsonException { LineNumber: { } line } ? checked((int)line + 1)
        : error.InnerException is { } inner ? JsonLine(inner) : null;

    private static void AnalyzeCalls(AssetAnalysis assets, Source source, List<Reference> references, List<ProjectDiagnostic> findings)
    {
        var tokens = source.Tokens;
        var shadowed = ParameterNames(tokens);
        for (int i = 0; i < tokens.Count; i++)
            if (i > 0 && tokens[i - 1].Text is "local" or "function" || i + 1 < tokens.Count && tokens[i + 1].Text == "=")
                shadowed.Add(tokens[i].Text);
        for (int i = 0; i + 2 < tokens.Count; i++)
        {
            if (!IsGlobalCall(tokens, i) || shadowed.Contains(tokens[i].Text)) continue;
            string name = tokens[i].Text;
            AnalyzeSystemUse(SystemFunctions.GetValueOrDefault(name), source.Path,
                ScriptPaths.IsVisualLuaPath(source.Path) ? null : tokens[i].Line, null, findings);
            AnalyzeNilArguments(source, i, findings);
            int argument = i + 2;
            bool simple = argument + 1 < tokens.Count && tokens[argument + 1].Text is "," or ")";
            if (!simple) continue;
            if (name == "play_audio" && tokens[argument + 1].Text == "," && argument + 3 < tokens.Count && tokens[argument + 3].Text is "," or ")")
            {
                string? audio = Literal(tokens[argument + 2]);
                if (!string.IsNullOrEmpty(audio)) assets.Check(AssetKind.Audio, source.Path, tokens[i].Line, audio);
            }
            if (name is "call" or "call_scene" or "goto" or "goto_scene" or "jump")
            {
                string? target = Literal(tokens[argument]);
                if (target == null && LuaSource.IsIdentifier(tokens[argument].Text)) target = tokens[argument].Text;
                if (target != null) references.Add(new(target, source.Path, tokens[i].Line, Identifier: tokens[argument].Token.Kind != LuaTokenKind.String));
            }
            var kind = name switch
            {
                "background" or "show_character" => AssetKind.Image,
                "play_music" or "play_sound" => AssetKind.Audio,
                "include_lua" or "include_cs" or "run_script" or "kne_subsystem" => AssetKind.Script,
                _ => (AssetKind?)null
            };
            if (kind is { } assetKind && Literal(tokens[argument]) is { Length: > 0 } resource)
                assets.Check(assetKind, source.Path, tokens[i].Line, resource);
        }
    }

    private static void AnalyzeNilArguments(Source source, int call, List<ProjectDiagnostic> findings)
    {
        var tokens = source.Tokens;
        int[] required = tokens[call].Text switch
        {
            "d" or "choice" or "kne_say" => [1], "set_window_size" => [0, 1],
            "register_character" or "update_character" or "set_speaker" or "text_pause" or "kne_random_branch" => [0],
            "show_character" or "play_music" or "play_sound" or "call" or "call_scene" or "goto" or "goto_scene" or
                "set_window_title" or "set_bg_color" or "show_title" or "show_screen" or "stop_audio" or
                "set_master_volume" or "kne_pause" or "kne_timer" or "kne_parallel" or "kne_async" or "kne_join" or "kne_wait_condition" or "kne_end" => [0],
            "play_audio" or "set_audio_channel" => [0, 1], "move_visual" or "animate_visual" or "camera" => [0, 1, 2, 3],
            "screen_shake" or "screen_flash" => [0, 1], _ => []
        };
        if (required.Length == 0) return;
        int start = call + 2, depth = 0, argument = 0;
        for (int i = start; i < tokens.Count; i++)
        {
            string text = tokens[i].Text;
            if (depth == 0 && text is "," or ")")
            {
                if (required.Contains(argument) && i == start + 1 && tokens[start].Text == "nil")
                    findings.Add(new(ProjectDiagnosticSeverity.Warning, "KNE303", source.Path, tokens[call].Line,
                        "Явный nil в обязательном аргументе " + (argument + 1) + " функции " + tokens[call].Text + "()."));
                if (text == ")") break;
                start = i + 1; argument++;
            }
            else if (tokens[i].Token.Kind is LuaTokenKind.Bracket or LuaTokenKind.InvalidBracket)
            {
                if (text is "(" or "[" or "{") depth++;
                else if (text is ")" or "]" or "}") depth--;
            }
        }
    }

    private static HashSet<string> ParameterNames(IReadOnlyList<Lexeme> tokens)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Text != "function" || tokens[i].Token.Kind == LuaTokenKind.String) continue;
            int start = i + 1;
            while (start < tokens.Count && tokens[start].Text is not ("(" or "end")) start++;
            if (start >= tokens.Count || tokens[start].Text != "(") continue;
            for (int p = start + 1; p < tokens.Count && tokens[p].Text != ")"; p++)
                if (LuaSource.IsIdentifier(tokens[p].Text)) names.Add(tokens[p].Text);
        }
        return names;
    }

    private static HashSet<string> AnalyzeGraph(VisualScript graph, string path, List<ProjectDiagnostic> findings)
    {
        var map = graph.Nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
        foreach (var node in graph.Nodes)
            foreach (var (_, target) in node.Outputs())
                if ((target == null && node.Kind != ScriptNodeKind.Comment) || (target != null && !map.ContainsKey(target)))
                    findings.Add(new(ProjectDiagnosticSeverity.Error, "KNE103", path, null, "Выход блока не соединён с существующим блоком: " + (target ?? "(нет цели)"), node.Id));
        return AnalyzeUnreachableBlocks(graph, path, findings, map);
    }

    private static HashSet<string> AnalyzeUnreachableBlocks(VisualScript graph, string path, List<ProjectDiagnostic> findings,
        IReadOnlyDictionary<string, ScriptNode>? map = null)
    {
        map ??= graph.Nodes.ToDictionary(node => node.Id, StringComparer.Ordinal);
        var starts = graph.Nodes.Where(n => n.Kind == ScriptNodeKind.Start).ToArray();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        if (starts.Length != 1) return visited;
        var pending = new Stack<string>(); pending.Push(starts[0].Id);
        foreach (var trigger in graph.Nodes.Where(node => node.IsTrigger)) pending.Push(trigger.Id);
        while (pending.TryPop(out string? id))
            if (visited.Add(id))
            {
                foreach (var (_, next) in map[id].Outputs())
                    if (next != null && map.ContainsKey(next)) pending.Push(next);
                if (map[id].Kind == ScriptNodeKind.SendFlow && map.TryGetValue(map[id].Target, out var anchor) && anchor.Kind == ScriptNodeKind.Anchor)
                    pending.Push(anchor.Id);
            }
        foreach (var node in graph.Nodes.Where(n => n.Kind is not (ScriptNodeKind.Comment or ScriptNodeKind.Initialization) && !visited.Contains(n.Id)))
            findings.Add(new(ProjectDiagnosticSeverity.Warning, "KNE304", path, null, "Блок недостижим из «Начала».", node.Id));
        return visited;
    }

    private static IReadOnlyList<Lexeme> FunctionBody(Source source, LuaFunctionDeclaration declaration)
    {
        var tokens = source.Tokens;
        int name = tokens.FindIndex(t => t.Line == declaration.Line && t.Text == declaration.Name);
        if (name < 0) return [];
        int opening = name + 1;
        while (opening < tokens.Count && tokens[opening].Text != "(") opening++;
        if (opening == tokens.Count || tokens[opening].Token.Partner is not { } closingPosition) return [];
        int closing = tokens.FindIndex(opening, t => t.Token.Start == closingPosition);
        if (closing < 0) return [];
        int end = BlockEnd(tokens, closing + 1);
        return end < 0 ? tokens.Skip(closing + 1).ToArray() : tokens.Skip(closing + 1).Take(end - closing - 1).Where(t => t.Text != ";").ToArray();
    }

    private static bool HasYield(IReadOnlyList<Lexeme> tokens) => tokens.Select((token, i) => (token, i))
        .Any(pair => pair.token.Text is "d" or "choice" or "kne_choice" or "kne_say" or "text_input" && IsGlobalCall(tokens, pair.i));

    private static void AnalyzeLoops(Source source, List<ProjectDiagnostic> findings)
    {
        for (int i = 0; i < source.Tokens.Count; i++)
        {
            if (source.Tokens[i].Text is not ("while" or "repeat") || source.Tokens[i].Token.Kind == LuaTokenKind.String) continue;
            if (source.Tokens[i].Text == "while" && i + 2 < source.Tokens.Count && source.Tokens[i + 1].Text == "false" && source.Tokens[i + 2].Text == "do") continue;
            int start = i + 1;
            if (source.Tokens[i].Text == "while")
            {
                while (start < source.Tokens.Count && source.Tokens[start].Text != "do") start++;
                start++;
            }
            int end = BlockEnd(source.Tokens, start);
            if (end < start) continue;
            if (!HasYield(source.Tokens.Skip(start).Take(end - start).ToArray()))
                findings.Add(new(ProjectDiagnosticSeverity.Warning, "KNE401", source.Path, source.Tokens[i].Line,
                    "Цикл без явного ожидания d()/kne_say()/choice(): проверьте условие завершения и длительность вычислений; возможна задержка или зависание."));
        }
    }

    private static void AnalyzeRecursion(List<Function> functions, List<ProjectDiagnostic> findings, CancellationToken token)
    {
        var map = functions.GroupBy(f => f.Name, StringComparer.Ordinal).Where(g => g.Count() == 1)
            .Select(g => g.First()).Where(f => f.Calls != null).ToDictionary(f => f.Name, StringComparer.Ordinal);
        var edges = map.Values.ToDictionary(f => f.Name, f => f.Calls!.Where(map.ContainsKey).ToArray(), StringComparer.Ordinal);
        foreach (var function in map.Values)
        {
            token.ThrowIfCancellationRequested();
            var pending = new Stack<string>(edges[function.Name]);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            bool recursive = false;
            while (pending.TryPop(out string? name))
            {
                token.ThrowIfCancellationRequested();
                if (name == function.Name) { recursive = true; break; }
                if (visited.Add(name)) foreach (string next in edges[name]) pending.Push(next);
            }
            if (recursive) findings.Add(new(ProjectDiagnosticSeverity.Warning, "KNE402", function.Path, function.Line,
                "Возможная рекурсия без явных d()/choice() в цепочке вызовов функции " + function.Name + "(); проверьте базовое условие и риск переполнения стека."));
        }
    }
}
