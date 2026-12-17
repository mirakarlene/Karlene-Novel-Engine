// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Windows.Media.Imaging;

namespace KNE;

/// <summary>Bounded decoded-image cache. Speculative loads run outside the UI and never advance the story.</summary>
internal sealed class SceneAssetCache
{
    private readonly object sync = new();
    private readonly Dictionary<string, (long Length, DateTime Modified, BitmapImage Image, long Bytes, long Access)> images = new(StringComparer.OrdinalIgnoreCase);
    private long bytes, access, generation;
    private long budget = 64 * 1024 * 1024;
    private int textureDivisor = 1;
    internal long CachedBytes { get { lock (sync) return bytes; } }
    internal int CachedCount { get { lock (sync) return images.Count; } }
    internal void Configure(GraphicsSettings settings)
    {
        settings.Validate();
        lock (sync)
        {
            int divisor = settings.TextureQuality switch { "half" => 2, "quarter" => 4, _ => 1 };
            if (divisor != textureDivisor) { images.Clear(); bytes = 0; textureDivisor = divisor; }
            budget = settings.CacheBudgetBytes; generation++; Trim(0);
        }
    }
    internal void Clear()
    {
        lock (sync) { generation++; images.Clear(); bytes = access = 0; }
    }
    internal void RetainForScene(ProjectInfo project, SceneVisuals visuals) => Retain(VisibleImages(project, visuals));

    private static HashSet<string> VisibleImages(ProjectInfo project, SceneVisuals visuals)
    {
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? path in new[] { visuals.Background, visuals.Character }) if (path != null) keep.Add(path);
        foreach (string path in visuals.UiConfigurations.Select(item => item.Style.Texture).OfType<string>()) keep.Add(PathSafety.ResolveRelative(project.Path, path));
        foreach (string path in project.Engine.Screens.Screens.Where(screen => screen.Id == visuals.OverlayScreen).SelectMany(screen => screen.Elements).Where(element => element.Type == "image").Select(element => element.Image).OfType<string>()) keep.Add(PathSafety.ResolveRelative(project.Path, path));
        if (project.Engine.Theme.BackgroundImage is { } background) keep.Add(PathSafety.ResolveRelative(project.Path, background));
        return keep;
    }

    private void Retain(HashSet<string> keep)
    {
        lock (sync)
        {
            generation++;
            foreach (string path in images.Keys.Where(path => !keep.Contains(path)).ToArray()) { bytes -= images[path].Bytes; images.Remove(path); }
        }
    }
    private void Trim(long incoming)
    {
        while (images.Count > 0 && (bytes > budget - incoming || images.Count >= (incoming == 0 ? 33 : 32)))
        {
            var oldest = images.MinBy(entry => entry.Value.Access);
            bytes -= oldest.Value.Bytes; images.Remove(oldest.Key);
        }
    }
    internal BitmapImage Load(string path, CancellationToken token = default)
    {
        path = Path.GetFullPath(path);
        token.ThrowIfCancellationRequested();
        var file = new FileInfo(path);
        long epoch; int divisor;
        lock (sync)
        {
            epoch = generation; divisor = textureDivisor;
            if (images.TryGetValue(path, out var cached) && cached.Length == file.Length && cached.Modified == file.LastWriteTimeUtc)
            { images[path] = cached with { Access = ++access }; return cached.Image; }
        }
        if (file.Length > 64 * 1024 * 1024) throw new InvalidDataException("Изображение больше 64 МБ.");
        var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad;
        if (divisor != 1)
        {
            using var source = File.OpenRead(path);
            var header = BitmapDecoder.Create(source, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            image.DecodePixelWidth = Math.Max(1, header.PixelWidth / divisor);
            image.DecodePixelHeight = Math.Max(1, header.PixelHeight / divisor);
        }
        image.CreateOptions = BitmapCreateOptions.IgnoreImageCache; image.UriSource = new Uri(path); image.EndInit(); image.Freeze();
        long cost = (long)image.PixelWidth * image.PixelHeight * 4;
        lock (sync)
        {
            token.ThrowIfCancellationRequested();
            if (epoch != generation) return image;
            if (images.Remove(path, out var previous)) bytes -= previous.Bytes;
            if (cost <= budget)
            {
                Trim(cost);
                images[path] = (file.Length, file.LastWriteTimeUtc, image, cost, ++access); bytes += cost;
            }
        }
        return image;
    }
    private sealed record SceneResources(string[] Images, string[] Targets);

    private sealed record ResourceIndex(
        Dictionary<string, SceneResources> Scenes, Dictionary<string, string> Functions);

    private ResourceIndex? resourceIndex;

    internal Task<BitmapImage?> PreloadOpeningAsync(ProjectInfo project, bool showMenu, CancellationToken token)
    {
        string? theme = project.Engine.Theme.BackgroundImage is { } path ? PathSafety.ResolveRelative(project.Path, path) : null;
        if (theme == null && (!showMenu || !project.Engine.Performance.Preloading)) return Task.FromResult<BitmapImage?>(null);
        return Task.Run(() =>
        {
            // Only first-screen assets are needed before opening. Scene and
            // neighbor images use the existing asynchronous scene preloader.
            if (showMenu && project.Engine.Performance.Preloading)
                foreach (string image in VisibleImages(project, SceneVisuals.Empty with { OverlayScreen = "main_menu" }).Take(24))
                    if (!image.Equals(theme, StringComparison.OrdinalIgnoreCase)) _ = TryPreload(image, token);
            return theme == null ? null : TryPreload(theme, token);
        }, token);
    }

    internal Task PreloadAsync(ProjectInfo project, string? scenePath, CancellationToken token) =>
        PreloadAsync(project, scenePath, null, false, token);

    internal Task PreloadAsync(ProjectInfo project, string? scenePath, SceneVisuals? visuals, bool unload, CancellationToken token)
    {
        if (!project.Engine.Performance.Preloading || scenePath == null) return Task.CompletedTask;
        return Task.Run(() =>
        {
            // Keep only resource references, since the Lua worker owns the parsed scripts.
            var index = resourceIndex ??= IndexResources(project, token);
            string full = PathSafety.ResolveRelative(project.Path, scenePath);
            index.Scenes.TryGetValue(full, out var scene);
            var current = visuals == null ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : VisibleImages(project, visuals);
            var next = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (scene != null)
            {
                current.UnionWith(scene.Images);
                foreach (string target in scene.Targets.Where(index.Functions.ContainsKey).Take(project.Engine.Performance.PreloadScenes))
                    if (index.Scenes.TryGetValue(index.Functions[target], out var neighbor)) next.UnionWith(neighbor.Images);
            }
            if (unload) Retain(current);

            // The current scene has first claim on the traversal budget. Decode visible images
            // last so speculative neighbors cannot evict images needed for the first frame.
            foreach (string path in current.Concat(next).Distinct(StringComparer.OrdinalIgnoreCase).Take(24).Reverse())
                _ = TryPreload(path, token);
        }, token);
    }

    private BitmapImage? TryPreload(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try { return Load(path, token); }
        catch (Exception error) when (error is IOException or NotSupportedException or ArgumentException or
            InvalidDataException or UnauthorizedAccessException or System.IO.FileFormatException or System.Runtime.InteropServices.COMException)
        { return null; }
    }

    private static ResourceIndex IndexResources(ProjectInfo project, CancellationToken token)
    {
        var scenes = new Dictionary<string, SceneResources>(StringComparer.OrdinalIgnoreCase);
        var functions = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in project.Files.Where(file => ScriptDocument.IsExecutablePath(file.FilePath)).Take(1000))
        {
            token.ThrowIfCancellationRequested();
            string path = file.FilePath;
            try
            {
                if (new FileInfo(path).Length > 2 * 1024 * 1024) continue;
                string source = VisualLua.ReadProjectSource(path);
                if (ScriptDocument.IsVisualPath(path))
                {
                    var graph = VisualScript.Parse(source);
                    functions.TryAdd(graph.FunctionName, path);
                    scenes[path] = new(
                        ResolveImages(project, graph.Nodes.Where(node => node.Kind is ScriptNodeKind.Background or ScriptNodeKind.Character).Select(node => node.Path)),
                        graph.Nodes.Where(node => node.Kind is ScriptNodeKind.GotoScene or ScriptNodeKind.CallScene or ScriptNodeKind.ConditionalGoto)
                            .Select(node => node.Path).Distinct(StringComparer.Ordinal).ToArray());
                    continue;
                }

                foreach (var declaration in LuaSource.Functions(source)) functions.TryAdd(declaration.Name, path);
                var images = new List<string>();
                var targets = new HashSet<string>(StringComparer.Ordinal);
                var tokens = LuaSyntax.Parse(source).Where(item => item.Kind != LuaTokenKind.Comment).ToArray();
                for (int i = 0; i + 2 < tokens.Length; i++)
                {
                    var call = source.AsSpan(tokens[i].Start, tokens[i].Length);
                    if (call is "goto" or "goto_scene" or "jump" or "call" or "call_scene")
                        targets.Add(source[tokens[i + 2].Start..tokens[i + 2].End].Trim('"', '\''));
                    if (call is not ("background" or "show_character")) continue;
                    var literal = tokens[i + 1].Kind == LuaTokenKind.String ? tokens[i + 1] : tokens[i + 2];
                    if (literal.Kind != LuaTokenKind.String || literal.Length < 2) continue;
                    string resource = source[(literal.Start + 1)..(literal.End - 1)];
                    // Dynamic expressions and escaped/long strings use normal runtime loading.
                    if (!resource.Contains('\\')) images.Add(resource);
                }
                scenes[path] = new(ResolveImages(project, images), targets.ToArray());
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException) { }
        }
        return new(scenes, functions);
    }

    private static string[] ResolveImages(ProjectInfo project, IEnumerable<string> resources)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string resource in resources)
        {
            if (string.IsNullOrWhiteSpace(resource)) continue;
            try { paths.Add(ResourcePaths.Resolve(project.Path, resource)); }
            catch (Exception error) when (error is IOException or ArgumentException) { }
            if (paths.Count >= 24) break;
        }
        return paths.ToArray();
    }
}
