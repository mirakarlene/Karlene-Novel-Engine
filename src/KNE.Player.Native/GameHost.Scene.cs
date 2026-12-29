// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using KNE.Graphics.Output;
using KNE.Graphics.Abstractions;
using KNE.Rendering;
using SkiaSharp;

namespace KNE.Player.Native;

internal sealed partial class GameHost
{
    private readonly ProjectShaderCache shaders = new();
    private readonly Dictionary<string,SceneImage> images = [];
    private SceneImage[] resident = [];
    private OutputFault? pendingLoss;

    // Implemented only in the acceptance build under tools/Kne.PlayerProbe.
    partial void BeforeDevice(OutputMode mode);
    partial void BeforeFrame(ref OutputFault? loss);
    partial void AfterFrame();

    private void Upload(SceneImage[] next)
    {
        // Retain references to the decoded pixels, including visible slot
        // thumbnails. A replacement device needs them before its first draw.
        resident = next;
        if (pendingLoss != null) return;
        try { Window.ReplaceImages(next); }
        catch (OutputFault loss) { pendingLoss = loss; }
    }

    private HashSet<string> previousImages = [];

    private async Task PrepareSceneAsync(SceneSnapshot scene, CancellationToken token)
    {
        if (graphics.Metrics is KNE.Graphics.Typography.TextEngine typography)
            typography.SetProjectFonts(scene.Fonts.ToDictionary(p => p.Key, p =>
            {
                if (!project.FontFiles.Contains(p.Value)) throw new InvalidDataException("Неизвестный шрифт.");
                return PathSafety.ResolveRelative(project.Root,p.Value);
            }));
        // Keep both sides of a transition resident until the renderer has
        // sampled its outgoing scene. Only decode files actually requested.
        var required = project.Layouts.Screens.SelectMany(s => s.Elements)
            .Where(e => e.Type == "image").Select(e => e.Image)
            .Append(scene.Background).Append(scene.Character).OfType<string>().ToHashSet();
        // Keep one outgoing generation, not every background ever visited.
        // ReplaceImages releases the backend's references after the switch.
        bool changed = false;
        foreach (var old in images.Keys.Where(k => !required.Contains(k) && !previousImages.Contains(k)).ToArray())
            changed |= images.Remove(old);
        previousImages = required;
        foreach (var path in required)
        {
            if (images.ContainsKey(path)) continue;
            if (!project.Images.TryGetValue(path, out var bytes)) throw new FileNotFoundException(path);
            long remaining = 128L * 1024 * 1024 - images.Values.Sum(i => i.Rgba.LongLength);
            var image = await Task.Run(() =>
            {
                using var codec = SKCodec.Create(new MemoryStream(bytes)) ?? throw new InvalidDataException(path);
                int w = codec.Info.Width, h = codec.Info.Height;
                if (w <= 0 || h <= 0 || (long)w * h > remaining / 4) throw new InvalidDataException("Слишком большая текстура " + path);
                using var bitmap = SKBitmap.Decode(codec, new SKImageInfo(w,h,SKColorType.Rgba8888,SKAlphaType.Premul))
                    ?? throw new InvalidDataException(path);
                return new SceneImage(new(path, 0, project.Root), w, h, bitmap.Bytes);
            }, token);
            token.ThrowIfCancellationRequested();
            images.Add(path, image);
            changed = true;
        }
        if (changed)
        {
            Upload([.. images.Values]);
            resources = resources with { Images = images.ToImmutableDictionary(p => p.Key,
                p => new Texture(p.Key,p.Value.Width,p.Value.Height)) };
        }
        if (!scene.Shaders.IsEmpty || !resources.Programs.IsEmpty ||
            scene.Scene?.Settings.EntryTransition.Kind == "custom" || scene.Scene?.Settings.ExitTransition.Kind == "custom")
            resources = (await Task.Run(() => shaders.Prepare(resources, scene, project.Shaders), token)).Resources;
    }
}
