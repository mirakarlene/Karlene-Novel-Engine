// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Silk.NET.OpenGL;
using Silk.NET.Vulkan;
using QueryPool = Silk.NET.Vulkan.QueryPool;
using QueryType = Silk.NET.Vulkan.QueryType;
using static SDL.SDL3;

namespace Kne.GraphicsPrototype.WindowProbe;

// Query pairs belong to the same two slots as their frames. Read only
// after the slot fence or at the very end, never wait on the current tick.
internal sealed class GpuSamples
{
    internal readonly Dictionary<long, double> Milliseconds = new(1024);
    internal readonly TransferTrace Trace = new();
    internal int RasterHeight = 720;
    internal long Submitted;
    internal int Uploads;
    internal long Bytes;
    internal void Uploaded(Pixels pixels)
    {
        Uploads++;
        Bytes += pixels.Rgba.Length;
    }
}

internal unsafe sealed partial class VulkanOutput
{
    public GpuSamples? Timing { get; init; }
    private uint timestampBits;
    private double timestampPeriod;

    private void CreateTimer(Slot slot)
    {
        if (timestampBits is 0 or > 64 || timestampPeriod <= 0) throw new NotSupportedException("Vulkan timestamps");
        var info = new QueryPoolCreateInfo(StructureType.QueryPoolCreateInfo, queryType: QueryType.Timestamp, queryCount: 2);
        Check(vk.CreateQueryPool(device, &info, null, out slot.Timestamps), "timestamps");
        releases.Push(() => vk.DestroyQueryPool(device, slot.Timestamps, null));
    }

    private void ReadTimer(Slot slot)
    {
        if (slot.Sample == 0) return;
        ulong* values = stackalloc ulong[2];
        Check(vk.GetQueryPoolResults(device, slot.Timestamps, 0, 2, 16, values, 8, QueryResultFlags.Result64Bit), "GPU times");
        ulong delta = unchecked(values[1] - values[0]) & (ulong.MaxValue >> (64 - (int)timestampBits));
        Timing!.Milliseconds.Add(slot.Sample, delta * timestampPeriod / 1e6);
        slot.Sample = 0;
    }

    public void Drain()
    {
        foreach (var slot in slots) { Wait(slot); ReadTimer(slot); }
    }
}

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
