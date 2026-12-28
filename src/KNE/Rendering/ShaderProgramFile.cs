// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;

namespace KNE;

// Validation and playback compile exactly the same project files. Reading
// programs does not construct an output target or require a WPF dispatcher.
internal sealed record ShaderProgramFile(string Path, CompiledShaderGraph Program)
{
    internal static ShaderProgramFile[] LoadPrograms(ProjectInfo project, IEnumerable<string>? paths = null, StartupTrace? trace = null)
    {
        var result = new List<ShaderProgramFile>();
        string[] selected = (paths ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (selected.Length > 16) throw new InvalidDataException("Одновременно допускается не более 16 шейдеров.");
        foreach (string relative in selected)
        {
            string full = PathSafety.ResolveRelative(project.Path, relative);
            if (!ScriptDocument.IsShaderPath(full)) throw new InvalidDataException("Ожидается файл .kneshader.");
            if (!EngineLaunch.PluginsEnabled && EngineLaunch.IsPluginPath(relative)) continue;
            if (new FileInfo(full).Length > 2 * 1024 * 1024) throw new InvalidDataException("Шейдер больше 2 МБ.");
            try
            {
                using var shader = trace?.Stage("Шейдер «" + System.IO.Path.GetFileName(full) + "»");
                string text;
                using (shader?.Children.Stage("Диск · чтение графа"))
                    text = File.ReadAllText(full);
                using var compiler = shader?.Children.Stage("Компиляция графа шейдера");
                var compiled = ShaderGraphCompiler.Compile(VisualScript.Parse(text), project.Path, full);
                // An unmodified texture needs no capture, native context, pipeline or framebuffer.
                if (!compiled.IsIdentity) result.Add(new(full, compiled));
            }
            catch (Exception error) when (error is not OutOfMemoryException) { throw new InvalidDataException(full + ": " + error.Message, error); }
        }
        return result.ToArray();
    }
}
