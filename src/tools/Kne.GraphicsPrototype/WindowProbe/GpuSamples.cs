// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Silk.NET.OpenGL;
using static SDL.SDL3;

namespace Kne.GraphicsPrototype.WindowProbe;

internal unsafe sealed partial class GlOutput
{
    public GpuSamples? Timing { get; init; }
    private readonly uint[] timers = new uint[4];
    private readonly long[] sampleIds = new long[2];

    private void CreateTimers()
    {
        foreach (var name in new[] { "glGenQueries", "glQueryCounter", "glGetQueryObjectui64v", "glDeleteQueries" })
            if (SDL_GL_GetProcAddress(name) == 0) throw new NotSupportedException(name);
        for (int i = 0; i < timers.Length; i++) timers[i] = gl.GenQuery();
    }

    private void ReadTimer(int index)
    {
        if (sampleIds[index] == 0) return;
        gl.GetQueryObject(timers[2 * index], QueryObjectParameterName.Result, out ulong start);
        gl.GetQueryObject(timers[2 * index + 1], QueryObjectParameterName.Result, out ulong end);
        Timing!.Milliseconds.Add(sampleIds[index], (end - start) / 1e6);
        sampleIds[index] = 0;
    }

    public void Drain()
    {
        Current();
        gl.Finish();
        for (int i = 0; i < pending.Length; i++) ReadTimer(i);
        Check("timestamp results");
    }
}
