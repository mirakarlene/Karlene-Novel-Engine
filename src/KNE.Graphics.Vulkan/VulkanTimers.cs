// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Silk.NET.Vulkan;

namespace KNE.Graphics.Vulkan;

internal unsafe sealed partial class VulkanOutput
{
    public GpuSamples? Timing { get; init; }
    private uint timestampBits => driver.timestampBits;
    private double timestampPeriod => driver.timestampPeriod;

    private void CreateTimer(Slot slot)
    {
        if (timestampBits is 0 or > 64 || timestampPeriod <= 0) throw new NotSupportedException("Vulkan timestamps");
        var info = new QueryPoolCreateInfo(StructureType.QueryPoolCreateInfo, queryType: QueryType.Timestamp,
            queryCount: Timing!.ProfilePasses ? Capacity : 2);
        Check(vk.CreateQueryPool(device, &info, null, out slot.Timestamps), "timestamps");
        if (Timing.ProfilePasses) slot.Trace = new(vk, slot.Timestamps);
        releases.Push(() => vk.DestroyQueryPool(device, slot.Timestamps, null));
    }

    private void ReadTimer(Slot slot)
    {
        if (slot.Sample == 0) return;
        var times = ReadTimes(slot, slot.Trace?.Count ?? 2);
        Timing!.Milliseconds.Add(slot.Sample, times[1]);
        if (slot.Trace != null) Timing.Passes.Add(slot.Sample, slot.Trace.Resolve(times));
        slot.Sample = 0;
    }

    // Both uploads and frames have already passed their fence here. Never
    // request WAIT_BIT. Pool indices 0 and 1 retain the whole-frame interval.
    private double[]? elapsed;
    private double[] ReadTimes(Slot slot, uint count)
    {
        elapsed ??= new double[slot.Trace == null ? 2 : Capacity];
        ulong* values = stackalloc ulong[(int)count];
        Check(vk.GetQueryPoolResults(device, slot.Timestamps, 0, count, 8*count, values, 8,
            QueryResultFlags.Result64Bit), "GPU times");
        ulong mask = ulong.MaxValue >> (64 - (int)timestampBits);
        for (int i = 1; i < count; i++)
            elapsed[i] = (unchecked(values[i] - values[0]) & mask) * timestampPeriod / 1e6;
        return elapsed;
    }

    public void Drain()
    {
        CheckOwner();
        foreach (var slot in slots) { Wait(slot); ReadTimer(slot); }
    }
}
