// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE;

/// <summary>An unsaved document executed only by an isolated editor preview session.</summary>
public sealed record EditorPreviewSource(string FilePath, string Source, string? EntryFunction = null,
    bool StepCommands = true, bool SceneTest = false, int? Seed = null, bool LuaDebug = false)
{
    internal string RelativePath(string projectPath)
    {
        string full = System.IO.Path.IsPathRooted(FilePath) ? PathSafety.EnsureInside(projectPath, FilePath) : PathSafety.ResolveRelative(projectPath, FilePath);
        return System.IO.Path.GetRelativePath(projectPath, full).Replace('\\', '/');
    }
}

public sealed record PreviewLocation(string File, int Line, string? NodeId, int? FunctionLine = null);

internal sealed record PreviewSeek(string File, int Line, string? NodeId, int? FunctionLine, bool NextText = false, int MaximumSteps = 2000)
{
    internal bool Matches(PreviewLocation? location) =>
        location != null && location.File.Replace('\\', '/').Equals(File, StringComparison.OrdinalIgnoreCase) &&
        (NodeId != null ? location.NodeId == NodeId :
            (FunctionLine == null || location.FunctionLine == null || FunctionLine == location.FunctionLine) && location.Line >= Line);
}
