// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Graphics.Abstractions;

namespace Graphics.Backends;

internal sealed record OutputLifetime(OutputMode Api, string LastStep, string? Adapter, Dictionary<string, int> Released);

internal sealed class AllocationLog
{
    internal readonly List<OutputLifetime> Lifetimes = [];
    internal readonly Dictionary<string, int> Created = new(), Released = new();
    internal void Add(string kind, int count = 1) => Created[kind] = Created.GetValueOrDefault(kind) + count;
    internal void Remove(string kind, int count = 1) => Released[kind] = Released.GetValueOrDefault(kind) + count;
    internal bool Balanced => Created.Keys.Union(Released.Keys).All(k => Created.GetValueOrDefault(k) == Released.GetValueOrDefault(k));
}

internal sealed class CaptureBuffer
{
    // One active readback at a time in this single-threaded diagnostic.
    // The test copies its expected frame before the next capture.
    internal byte[] Frame = [], BottomUp = [], Reference = [];
    internal static byte[] Size(ref byte[] data, int bytes) => data.Length == bytes ? data : data = new byte[bytes];
}

// One queue per test case. Never change process-wide loader settings.
internal sealed class FaultPlan(CancellationToken token, Queue<string> faults, OutputMode api, AllocationLog log, CaptureBuffer buffer, bool validation, bool exactSize = false)
{
    internal string? Adapter { get; set; }
    internal bool Validation => validation;
    internal bool ExactSize => exactSize;
    internal CaptureBuffer Buffer => buffer;
    internal AllocationLog Log => log;
    internal string Stage { get; private set; } = "loader";
    internal bool Take(string name)
    {
        token.ThrowIfCancellationRequested();
        if (!faults.TryPeek(out var fault) || fault != $"{api}/{name}") return false;
        Console.WriteLine($"injected={faults.Dequeue()}");
        return true;
    }

    internal void Step(string name)
    {
        Stage = name;
        if (Take(name)) throw new OutputFault(name, "injected");
        if (name == "submitted" && api == OutputMode.Vulkan && Take("device-lost"))
            throw new OutputFault(name, "ErrorDeviceLost", OutputLoss.Device);
        if (name is "acquire" or "present")
        {
            if (Take(name + "-outdated")) throw new OutputFault(name, "ErrorOutOfDateKhr", OutputLoss.Outdated);
            if (Take(name + "-surface")) throw new OutputFault(name, "ErrorSurfaceLostKhr", OutputLoss.Surface);
        }
    }
}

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
