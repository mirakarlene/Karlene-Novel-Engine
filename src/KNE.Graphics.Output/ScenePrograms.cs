// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using KNE.Graphics.Backends;

namespace KNE.Graphics.Output;

// Resolve only the requested API. The player never searches a working
// directory for shaders and does not run an SDK compiler during startup.
internal static class ScenePrograms
{
    private static readonly Lazy<ShaderPair> vulkan = new(() => Load(".spv"));
    private static readonly Lazy<ShaderPair> openGl = new(() => Load(""));

    internal static ShaderPair For(OutputMode api) => api switch
    {
        OutputMode.Vulkan => vulkan.Value,
        OutputMode.OpenGL => openGl.Value,
        _ => throw new ArgumentOutOfRangeException(nameof(api))
    };

    private static ShaderPair Load(string suffix) => new(Read("Scene.vert" + suffix), Read("Scene.frag" + suffix));

    private static byte[] Read(string name)
    {
        using var stream = typeof(ScenePrograms).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidDataException($"Missing scene program {name}");
        var result = new byte[checked((int)stream.Length)];
        stream.ReadExactly(result);
        return result;
    }
}
