// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text.Json;
#if !KNE_NATIVE_EDITOR
using System.Windows.Media.Imaging;
#endif
using KNE.Analysis;

namespace KNE;

/// <summary>One full run over saved files. Drafts are only accepted by editor consumers.</summary>
internal sealed class SavedAnalysisInput : HostAnalysisInput, IAsyncDisposable
{
    private readonly string root;
    private readonly ProjectPerformanceSettings performance;
    private readonly Exception? performanceError;
    private readonly SyntaxCheckSession syntax = new();
    private readonly FrameCatalog.AnalysisBuilder frames = new();
    private int pendingScripts;
    private readonly Dictionary<string, (int Width, int Height)> dimensions = new(StringComparer.OrdinalIgnoreCase);

    internal SavedAnalysisInput(string projectRoot, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        root = PathSafety.NormalizeDirectory(projectRoot);
        PathSafety.RejectLinks(root);
        try { performance = PerformanceSettingsStore.LoadProject(root); }
        catch (Exception error) when (ProjectSystemScan.Reportable(error))
        {
            // Enumeration also needs a saves directory. A damaged settings file
            // must yield KNE009 without suppressing unrelated documents.
            performanceError = error;
            performance = new();
        }
        var snapshot = ProjectLoader.EnumerateFiles(root, token, performance);
        Warnings = snapshot.Warnings;
        Documents = snapshot.Files.Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Where(path => ScriptPaths.IsExecutablePath(path) || ScriptPaths.IsShaderPath(path) ||
                path.StartsWith("engine/", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
    }

    public override string Name => Path.GetFileName(root);
    public override IReadOnlyList<string> Warnings { get; }
    public override IEnumerable<string> Documents { get; }

    public override async Task<AnalysisProject> ReadConfigurationAsync(CancellationToken token)
    {
        string config = await File.ReadAllTextAsync(PathSafety.ResolveRelative(root, "project.json"), token).ConfigureAwait(false);
        var configuration = JsonSerializer.Deserialize<ProjectConfiguration>(config, ProjectConfiguration.JsonOptions)
            ?? throw new InvalidDataException("project.json не должен содержать null.");

        string? versionError = null;
        try { ProjectCompatibility.CheckEngineVersion(configuration); }
        catch (InvalidDataException error) { versionError = error.Message; }
        var errors = new List<string>();
        var project = new ProjectInfo { Path = root, Configuration = configuration };
        var entries = new[] { configuration.EntryPoints?.InitScript, configuration.EntryPoints?.MainScene }
            .OfType<string>().Concat(ProjectLifecycle.Paths(configuration.EntryPoints)).ToArray();
        foreach (string entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry)) continue;
            try
            {
                string full = entry == configuration.EntryPoints?.InitScript ? project.InitScriptPath :
                    entry == configuration.EntryPoints?.MainScene ? project.MainScenePath : PathSafety.ResolveRelative(root, entry);
                if (!File.Exists(full)) errors.Add("Не найден файл entry_points: " + entry);
            }
            catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
            { errors.Add(error.Message); }
        }
        return new(configuration.DisplayName(Name), configuration.Metadata?.DefaultLanguage, entries, errors, versionError);
    }

    public override GraphicsFacts Graphics()
    {
        if (performanceError != null) throw new InvalidDataException(performanceError.Message, performanceError);
        string label = ProjectPerformanceSettings.RenderProxies.Single(option => option.Value == performance.RenderProxy).Label;
        return new(performance.RenderProxy, label, performance.SkiaBackend, performance.Graphics.MsaaSamples);
    }

    internal Action<string,string>? ObserveSource { get; init; }

    public override async Task<string?> ReadAsync(string path, CancellationToken token)
    {
        // A missing executable would shift all subsequent numeric identities.
        // Count before I/O, and acknowledge only a fully indexed document.
        if (ScriptPaths.IsExecutablePath(path)) pendingScripts++;
        string full = PathSafety.ResolveRelative(root, path);
        if (new FileInfo(full).Length > ProjectSources.Limit) return null;
        string text = await File.ReadAllTextAsync(full, token).ConfigureAwait(false);
        ObserveSource?.Invoke(path, text);
        return text;
    }

    public override AssetFacts Asset(AssetKind kind, string resource)
    {
        string full = PathSafety.ResolveRelative(root, resource);
        if (kind == AssetKind.Script) full = PathSafety.EnsureInside(root, VisualLua.ResolveTwin(full));
        if (!File.Exists(full)) return new(false);
        if (kind == AssetKind.Audio) return new(true, SupportedAudio: ResourcePaths.IsAudioExtension(Path.GetExtension(full)));
        if (kind != AssetKind.Image) return new(true);
        if (!dimensions.TryGetValue(full, out var size)) dimensions.Add(full, size = ReadSize(full));
        return new(true, size.Width, size.Height);
    }

    private static (int Width, int Height) ReadSize(string path)
    {
        try
        {
#if KNE_NATIVE_EDITOR
            using var codec = SkiaSharp.SKCodec.Create(path);
            return codec == null ? default : (codec.Info.Width, codec.Info.Height);
#else
            // Inspect dimensions through WIC without creating a decoded copy of the image.
            using var stream = File.OpenRead(path);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames.FirstOrDefault();
            return frame == null ? default : (frame.PixelWidth, frame.PixelHeight);
#endif
        }
        catch (Exception error) when (error is IOException or NotSupportedException or FormatException or UnauthorizedAccessException or InvalidOperationException)
        { return default; }
    }

    public override (string Target, string Screen) CheckShader(string path, GraphDocumentData graph)
    {
#if KNE_NATIVE_EDITOR
        var result = NativeGraph.CompileShader((GraphDocument)graph, root, path);
        return (result.Target, result.Screen);
#else
        try
        {
            var compiled = ShaderGraphCompiler.Compile((VisualScript)graph, root, PathSafety.ResolveRelative(root, path));
            _ = compiled.ToHlsl();
            return (compiled.Target, compiled.Screen);
        }
        catch (Veldrid.SPIRV.SpirvCompilationException error) { throw new InvalidDataException(error.Message, error); }
#endif
    }

    public override IEnumerable<ValidationIssue> Validate(GraphDocumentData graph) =>
#if KNE_NATIVE_EDITOR
        []; // No SDK is loaded in the native editor until the v2 switch.
#else
        PluginCatalog.Current is { } api && api.ProjectDirectory.Equals(root, StringComparison.OrdinalIgnoreCase)
            ? api.Validate((VisualScript)graph).Select(item => new ValidationIssue(item.Message, item.NodeId, item.IsError)) : [];
#endif

    public override async Task<SyntaxResult> CheckSyntaxAsync(string path, string prepared, CancellationToken token)
    {
        frames.AddCode(path, prepared, token);
        pendingScripts--;
        var result = await syntax.CheckAsync(prepared, token).ConfigureAwait(false);
        return new(result.Error, result.Line);
    }

    protected override void RecordGraph(string path, VisualScript graph, IReadOnlyDictionary<string, int>? lines, CancellationToken token)
    {
        frames.AddGraph(path, graph, lines, token);
        pendingScripts--;
    }

    internal FrameCatalog? FinishFrames(CancellationToken token) => frames.Finish(root, pendingScripts == 0, token);

    public ValueTask DisposeAsync() => syntax.DisposeAsync();
}
