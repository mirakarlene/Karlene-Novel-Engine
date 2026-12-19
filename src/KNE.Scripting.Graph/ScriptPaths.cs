// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

public static class ScriptPaths
{
    /// <summary>Recognizes the visual source extension without accessing the filesystem.</summary>
    /// <param name="path">A filename or path.</param>
    /// <returns>True for .knegraph, ignoring case.</returns>
    public static bool IsVisualPath(string path) =>
        Path.GetExtension(path).Equals(".knegraph", StringComparison.OrdinalIgnoreCase);
    /// <summary>Recognizes dedicated GPU data-flow graphs.</summary>
    public static bool IsShaderPath(string path) => Path.GetExtension(path).Equals(".kneshader", StringComparison.OrdinalIgnoreCase);
    /// <summary>Recognizes either editable visual document without treating shaders as game scripts.</summary>
    public static bool IsGraphPath(string path) => IsVisualPath(path) || IsShaderPath(path) || IsVisualLuaPath(path);
    public static bool IsVisualLuaPath(string path) => Path.GetExtension(path).Equals(".vlua", StringComparison.OrdinalIgnoreCase);
    public static bool IsLuaPath(string path) => Path.GetExtension(path).Equals(".lua", StringComparison.OrdinalIgnoreCase) || IsVisualLuaPath(path);
    public static bool IsExecutablePath(string path) => IsCodePath(path) || IsVisualPath(path) || IsVisualLuaPath(path);

    /// <summary>Recognizes manually editable scenario source extensions.</summary>
    /// <param name="path">A filename or path.</param>
    /// <returns>True for .lua or .krl, ignoring case.</returns>
    public static bool IsCodePath(string path) => Path.GetExtension(path).ToLowerInvariant() is ".lua" or ".krl";
}
