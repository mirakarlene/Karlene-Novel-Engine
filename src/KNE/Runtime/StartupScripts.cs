// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;

namespace KNE;

/// <summary>Builds a deterministic startup order from leading init(integer) declarations.</summary>
public static class StartupScripts
{
    /// <summary>Includes the legacy init script at priority zero and opt-in Lua/KRL files; lower numbers run first.</summary>
    public static IReadOnlyList<StartupScript> Plan(ProjectInfo project)
    {
        string primary = project.InitScriptPath;
        var paths = project.Files.Where(f => ScriptDocument.IsExecutablePath(f.FilePath)).Select(f => f.FilePath)
            .Append(primary).Distinct(StringComparer.OrdinalIgnoreCase);
        var scripts = new List<StartupScript>();
        foreach (string candidate in paths)
        {
            string path = PathSafety.EnsureInside(project.Path, candidate);
            string source = VisualLua.ReadProjectSource(path);
            (int? Priority, string Source) declaration;
            try
            {
                if (ScriptDocument.IsVisualPath(path))
                {
                    var graph = VisualScript.Parse(source);
                    if (graph.InitPriority is int priority) scripts.Add(new(path, priority, graph.Compile()));
                    continue;
                }
                declaration = Declaration(source);
            }
            catch (InvalidDataException ex) { throw new InvalidDataException("Инициализация «" + Path.GetRelativePath(project.Path, path) + "»: " + ex.Message, ex); }
            if (declaration.Priority != null || path.Equals(primary, StringComparison.OrdinalIgnoreCase))
                scripts.Add(new(path, declaration.Priority ?? 0, declaration.Source));
        }
        return scripts.OrderBy(s => s.Priority).ThenBy(s => Path.GetRelativePath(project.Path, s.Path).Replace('\\', '/'), StringComparer.Ordinal).ToArray();
    }

    public static (int? Priority, string Source) Declaration(string source) => LuaInitialization.Declaration(source);
}

/// <summary>A validated startup file with its effective priority and declaration-free Lua source.</summary>
public sealed record StartupScript(string Path, int Priority, string Source);
