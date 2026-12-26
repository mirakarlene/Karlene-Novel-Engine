// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;

namespace KNE.Graphics.Backends;

internal sealed record FailureDetail(string Stage, string Message);
internal sealed record OutputLifetime(OutputMode Api, string LastStep, string? Adapter,
    IReadOnlyList<FailureDetail> Failures, Dictionary<string, int> Created, Dictionary<string, int> Released);

internal sealed class AllocationLog(AllocationLog? aggregate = null)
{
    internal readonly List<OutputLifetime> Lifetimes = [];
    internal readonly Dictionary<string, int> Created = new(), Released = new();
    internal void Add(string kind, int count = 1)
    {
        Created[kind] = Created.GetValueOrDefault(kind) + count;
        aggregate?.Add(kind, count);
    }
    internal void Remove(string kind, int count = 1)
    {
        if (count == 0) return;
        Released[kind] = Released.GetValueOrDefault(kind) + count;
        aggregate?.Remove(kind, count);
    }
    internal bool Balanced => Created.Keys.Union(Released.Keys).All(k => Created.GetValueOrDefault(k) == Released.GetValueOrDefault(k));
}

internal sealed class CaptureBuffer
{
    // One active readback at a time in this single-threaded diagnostic.
    // The test copies its expected frame before the next capture.
    internal byte[] Frame = [], BottomUp = [], Reference = [];
    internal static byte[] Size(ref byte[] data, int bytes) => data.Length == bytes ? data : data = new byte[bytes];
}

internal static class OutputLog
{
    // Never redirect process-wide output from a player or preview.
    [ThreadStatic] internal static Action<string>? Write;
}

internal abstract class OutputDiagnostics(OutputMode api, AllocationLog log, CaptureBuffer buffer, bool validation, bool exactSize)
{
    internal int? AdapterIndex { get; init; }
    // Override the FIFO request only for a controlled presentation comparison.
    internal uint? PreferredImages { get; init; }
    internal string? Adapter { get; set; }
    protected OutputMode Mode => api;
    internal bool Validation => validation;
    internal bool ExactSize => exactSize;
    internal CaptureBuffer Buffer => buffer;
    // Each concurrent window has its own ledger. A shared counter alone
    // could conceal a leak in one client behind a double free in another.
    internal AllocationLog Log { get; } = new(log);
    private readonly List<FailureDetail> failures = [];
    internal void Failed(Exception error) =>
        failures.Add(new(error is OutputFault fault ? fault.Stage : Stage, error.Message));
    internal void Complete() => log.Lifetimes.Add(new(api, Stage, Adapter, failures, Log.Created, Log.Released));
    internal string Stage { get; private set; } = "loader";
    internal abstract void OnStep(string name);
    internal abstract OutputLoss? Loss(string stage);
    internal abstract bool Refresh(string stage);

    internal void Step(string name)
    {
        Stage = name;
        OnStep(name);
    }
}

// Query pairs belong to the same two slots as their frames. Read only
// after the slot fence or at the very end, never wait on the current tick.
internal sealed class GpuSamples
{
    // Only the explicit Vulkan workload experiment enables pass markers.
    // Keep the existing two-query measurement as an independent control.
    internal bool ProfilePasses { get; init; }
    internal bool BatchOpening { get; init; }
    internal long UploadTicks, UploadWaitTicks;
    internal long FirstFilterTicks;
    internal int UploadSubmissions;
    internal readonly List<(long Bytes, double Ms)> Transfers = [];
    internal readonly Dictionary<long, GpuPasses> Passes = [];
    internal readonly Dictionary<long, double> Milliseconds = new(1024);
    internal readonly TransferTrace Trace = new();
    internal int RasterHeight = 720;
    internal double? CaptureScale;
    internal long Submitted;
    internal int Uploads;
    internal long Bytes;
    internal void Uploaded(Pixels pixels)
    {
        Uploads++;
        Bytes += pixels.Rgba.Length;
    }
}

internal readonly record struct GpuPasses(double Native, double Skia, double Shader, double Final,
    int SkiaPasses, int ShaderPasses, int Barriers, int SkiaBarriers, int Copies, int Submits);
