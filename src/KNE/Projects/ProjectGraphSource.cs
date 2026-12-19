// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Runtime.CompilerServices;

namespace KNE;

// Project traversal and the editor's extension/size checks belong to the host.
// Stream one scene at a time so a broken unrelated file cannot hide other recipes.
internal static class ProjectGraphSource
{
    internal static async IAsyncEnumerable<(string Path, VisualScript Graph)> ReadScenesAsync(
        string root, [EnumeratorCancellation] CancellationToken token)
    {
        var project = await ProjectLoader.LoadProjectAsync(root, token);
        foreach (var file in project.Files.Where(file => ScriptPaths.IsVisualPath(file.FilePath)))
        {
            token.ThrowIfCancellationRequested();
            ScriptDocument doc;
            try { doc = await ScriptDocument.OpenAsync(root, file.FilePath, token); }
            catch (Exception error) when (error is InvalidDataException or ArgumentException) { continue; }
            yield return (Path.GetRelativePath(root, file.FilePath), doc.Graph!);
        }
    }
}
