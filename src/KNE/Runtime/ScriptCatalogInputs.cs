// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;

namespace KNE;

/// <summary>Host-only file discovery for one inspection, including plugin exclusions and the editor overlay.</summary>
internal sealed class ScriptCatalogInputs
{
    private readonly HashSet<string> extensionSources;
    private readonly EditorPreviewSource? draft;
    private readonly string? draftPath;
    internal IEnumerable<string> Paths { get; }
    internal string InitPath { get; }

    internal ScriptCatalogInputs(ProjectInfo project, EditorPreviewSource? editorSource, bool pluginsEnabled,
        IEnumerable<string>? loadedFiles)
    {
        pluginsEnabled = pluginsEnabled && project.Engine.Security.AllowPlugins;
        // ResolveEntry checks the disk and legacy aliases. Resolve once so every
        // declaration in this scan uses the same initializer as the path list.
        InitPath = project.InitScriptPath;
#if KNE_LIDARA_HOST || KNE_LIDARA_EXPORT
        // Keep v2 sources out of the story VM, including during export
        // preflight. The v1 manifest reader intentionally rejects apiVersion 2.
        if (GameExtensionProfile.Matches(project, default))
            extensionSources = GameExtensionProfile.Sources(project);
        else
#endif
        extensionSources = pluginsEnabled ? PluginHost.ManifestSourcePaths(project.Path) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var applicationSources = ApplicationPluginFiles.Normalize(project.ApplicationPlugins).ToHashSet(StringComparer.OrdinalIgnoreCase);
        extensionSources.UnionWith(applicationSources);
        draft = editorSource;
        draftPath = editorSource?.RelativePath(project.Path);
        Paths = (loadedFiles ?? ProjectLoader.EnumerateFiles(project.Path, CancellationToken.None).Files)
            .Where(ScriptDocument.IsExecutablePath)
            .Where(p => pluginsEnabled || !EngineLaunch.IsPluginPath(Path.GetRelativePath(project.Path, p)) && !applicationSources.Contains(p))
            .Append(InitPath).Append(project.MainScenePath).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => Path.GetRelativePath(project.Path, p), StringComparer.Ordinal);
    }

    internal bool IsExtension(string path) => extensionSources.Contains(path);

    internal string Read(string full, string path, out bool overridden)
    {
        overridden = path.Equals(draftPath, StringComparison.OrdinalIgnoreCase);
        return overridden ? draft!.Source : VisualLua.ReadProjectSource(full);
    }
}
