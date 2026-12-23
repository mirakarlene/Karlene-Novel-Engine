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
        CheckOwner();
        foreach (var slot in slots) { Wait(slot); ReadTimer(slot); }
    }
}
