// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text.Json;

namespace KNE;

// One transaction per dialog. Returning to a function reads its unsaved draft.
// A rename checks the original file set before rewriting any static references.
internal sealed class SceneParameterSession
{
    private readonly ProjectInfo project;
    private ScenePerformanceDocument document;
    internal IReadOnlyList<SceneDefinition> Definitions;
    internal readonly Dictionary<SceneDefinition, ScenePerformanceSettings> Drafts = [];
    internal readonly Dictionary<SceneDefinition, string> Names = [];
    private readonly Dictionary<string, byte[]?> originals = new(StringComparer.OrdinalIgnoreCase);

    internal SceneParameterSession(ProjectInfo project)
    {
        this.project = project;
        document = PerformanceSettingsStore.LoadScenes(project.Path);
        Definitions = SceneDefinition.Read(project);
        CaptureOriginals();
    }

    internal ScenePerformanceSettings Read(SceneDefinition scene) =>
        Drafts.GetValueOrDefault(scene) ?? document.For(scene.Path,scene.Function);

    internal async Task SaveAsync(Action<IReadOnlyList<string>>? validateWrites)
    {
        foreach (var draft in Drafts.Values) draft.Validate(project.Path);
        foreach (string shader in Drafts.Values.SelectMany(d => new[] { d.EntryTransition, d.ExitTransition }).Where(t => t.Kind == "custom").Select(t => t.Shader!).Distinct())
#if KNE_NATIVE_EDITOR
            NativeGraph.ReadShader(project.Path,shader);
#else
            _ = ShaderProgramFile.LoadPrograms(project, [shader]);
#endif
        var renames = Names.Where(pair => pair.Value != pair.Key.Function).ToDictionary(pair => pair.Key, pair => pair.Value);
        if (renames.Count > 0)
        {
            var current = ProjectLoader.EnumerateFiles(project.Path, CancellationToken.None).Files.Where(Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!current.SetEquals(originals.Keys.Where(Source))) throw new IOException("Список сценариев изменён вне окна. Откройте параметры сцены заново.");
        }
        var updates = SceneRenaming.Plan(project, renames); validateWrites?.Invoke(updates.Keys.ToArray());
        var next = JsonSerializer.Deserialize<ScenePerformanceDocument>(JsonSerializer.Serialize(document, EngineSettings.JsonOptions), EngineSettings.JsonOptions)!;
        var moved = renames.Where(pair => next.Functions.TryGetValue(pair.Key.Path, out var file) && file.ContainsKey(pair.Key.Function)).ToDictionary(pair => pair.Key, pair => next.Functions[pair.Key.Path][pair.Key.Function]);
        foreach (var pair in renames) if (next.Functions.TryGetValue(pair.Key.Path, out var file)) file.Remove(pair.Key.Function);
        foreach (var pair in moved) next.Functions[pair.Key.Path][renames[pair.Key]] = pair.Value;
        foreach (var pair in Drafts)
        {
            if (!next.Functions.TryGetValue(pair.Key.Path, out var functions)) next.Functions[pair.Key.Path] = functions = new(StringComparer.Ordinal);
            functions[Names.GetValueOrDefault(pair.Key, pair.Key.Function)] = pair.Value;
        }
        next.Validate(project.Path); string filePath = PathSafety.ResolveRelative(project.Path, "engine/scene-performance.json"); byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(next, EngineSettings.JsonOptions); if (bytes.Length > 1024 * 1024) throw new InvalidDataException("Параметры сцен больше 1 МБ."); updates[filePath] = bytes;
        await ProjectSettingsTransaction.CommitAsync(updates, originals);
        document = next; Drafts.Clear(); Names.Clear(); Definitions = SceneDefinition.Read(project); CaptureOriginals();
        project.Engine.ScenePerformance.Scenes = next.Scenes; project.Engine.ScenePerformance.Functions = next.Functions;
    }

    private static bool Source(string path) => ScriptDocument.IsCodePath(path) || ScriptDocument.IsVisualPath(path);
    private void CaptureOriginals()
    {
        originals.Clear(); foreach (var file in project.Files.Where(f => Source(f.FilePath))) originals[file.FilePath] = ProjectSettingsTransaction.Read(file.FilePath);
        string sceneFile = PathSafety.ResolveRelative(project.Path, "engine/scene-performance.json"); originals[sceneFile] = ProjectSettingsTransaction.Read(sceneFile);
    }
}
