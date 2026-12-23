// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using SkiaSharp;

namespace KNE.Graphics.Backends;

// Per client. The optional limit is shared by idle textures and targets.
// The other limits include pinned entries and both sides of a replacement.
internal sealed record MemoryLimits(long Queue = 128L << 20, int Workers = 2,
    long Textures = 128L << 20, long Targets = 64L << 20, long Optional = 64L << 20)
{
    internal void Validate()
    {
        if (Queue <= 0 || Workers <= 0 || Textures <= 0 || Targets <= 0 || Optional < 0)
            throw new ArgumentOutOfRangeException(nameof(MemoryLimits));
    }
}

internal sealed class ResourceLimit(string kind, long needed, long allowed)
    : InvalidOperationException($"{kind}: need {needed}, limit {allowed}");

internal readonly record struct ImageSource(TextureRequest Request, string Path, long EncodedBytes)
{
    // Path is resolved by the host. A frame cannot supply a filesystem path.
    internal TextureRequest Identity => IdentityOf(Request);
    internal static TextureRequest IdentityOf(TextureRequest request) => request with
    {
        Key = request.Key with { Revision = request.ContentRevision ?? request.Key.Revision },
        ContentRevision = null
    };

    internal (int Width, int Height, long Reservation) Describe()
    {
        if (EncodedBytes is <= 0 or > int.MaxValue) throw new InvalidDataException("Encoded size");
        var (w, h) = Dimensions(Request);
        long bytes = checked(Request.Width * Request.Height * 4);
        if (w != Request.Width || h != Request.Height) bytes += w * h * 4;
        return (w, h, EncodedBytes + bytes);
    }

    internal static (int Width, int Height) Dimensions(TextureRequest request)
    {
        var (key, w, h, format) = request;
        int divisor = key.Variant switch
        {
            "original" => 1, "half" => 2, "quarter" => 4,
            _ => throw new InvalidDataException("Unknown decode variant")
        };
        if (format != default || w <= 0 || h <= 0 || key.Revision < 0 || request.ContentRevision < 0 ||
            string.IsNullOrWhiteSpace(key.Id) || string.IsNullOrWhiteSpace(key.Project))
            throw new InvalidDataException("Expected versioned premultiplied RGBA8");
        _ = checked(w * h * 4);
        return (Math.Max(1, w / divisor), Math.Max(1, h / divisor));
    }
}

internal sealed class ImageLoader : IDisposable
{
    private sealed class Job(ImageSource source, long size)
    {
        internal readonly ImageSource Source = source;
        internal readonly long Size = size;
        internal readonly CancellationTokenSource Stop = new();
        internal Task<Pixels> Result = null!;
        internal int Users;
        internal bool Finished;
        internal bool Required;
    }

    private readonly Dictionary<TextureRequest, Job> jobs = [];
    private readonly SemaphoreSlim slots;
    private readonly long capacity;
    private readonly Func<ImageSource, CancellationToken, Task<Pixels>> decode;
    private bool closed;
    private long reserved, peak;
    private int reads, decodes, active, busiest;
    internal (long Reserved, long Peak, int Reads, int Decodes, int Busiest, int Jobs) Stats
    {
        get { lock (jobs) return (reserved, peak, reads, decodes, busiest, jobs.Count); }
    }

    internal ImageLoader(MemoryLimits limits, Func<ImageSource, CancellationToken, Task<Pixels>>? decoder = null)
    {
        limits.Validate();
        capacity = limits.Queue;
        slots = new(limits.Workers);
        decode = decoder ?? ReadAsync;
    }

    // A completed result stays charged until the last consumer finishes its
    // upload. An abandoned decoder stays charged until it really exits.
    internal async Task<Lease> LoadAsync(ImageSource source, CancellationToken token, bool prefetch = false)
    {
        token.ThrowIfCancellationRequested();
        var (_, _, size) = source.Describe();
        Job job;
        lock (jobs)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            if (!jobs.TryGetValue(source.Identity, out job!))
            {
                if (size > capacity - reserved)
                {
                    if (!prefetch) CancelPrefetch();
                    throw new ResourceLimit("decode queue", checked(reserved + size), capacity);
                }
                job = new(source, size);
                jobs.Add(source.Identity, job);
                reserved += size;
                peak = Math.Max(peak, reserved);
                job.Result = Task.Run(() => RunAsync(job));
            }
            else if (job.Source.Path != source.Path || job.Source.EncodedBytes != source.EncodedBytes)
                throw new InvalidDataException("Conflicting sources for the same texture");
            job.Users++;
            job.Required |= !prefetch;
        }
        try
        {
            var pixels = await job.Result.WaitAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            lock (jobs) ObjectDisposedException.ThrowIf(closed, this);
            return new(pixels, () => Release(job));
        }
        catch { Release(job); throw; }
    }

    private async Task<Pixels> RunAsync(Job job)
    {
        try
        {
            var token = job.Stop.Token;
            await slots.WaitAsync(token).ConfigureAwait(false);
            try
            {
                lock (jobs) busiest = Math.Max(busiest, ++active);
                var pixels = await decode(job.Source, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return pixels;
            }
            finally
            {
                lock (jobs) active--;
                slots.Release();
            }
        }
        finally
        {
            lock (jobs)
            {
                job.Finished = true;
                if (job.Users == 0) Retire(job);
            }
        }
    }

    private void Release(Job job)
    {
        lock (jobs)
        {
            if (--job.Users != 0) return;
            if (job.Finished) Retire(job);
            else Cancel(job);
        }
    }

    private void Cancel(Job job)
    {
        // Detach before cancelling, so an immediate retry gets a fresh task.
        if (jobs.TryGetValue(job.Source.Identity, out var current) && current == job)
            jobs.Remove(job.Source.Identity);
        _ = job.Stop.CancelAsync();
    }

    private void Retire(Job job)
    {
        if (jobs.TryGetValue(job.Source.Identity, out var current) && current == job)
            jobs.Remove(job.Source.Identity);
        reserved -= job.Size;
        job.Stop.Dispose();
    }

    internal void CancelPrefetch()
    {
        lock (jobs)
            foreach (var job in jobs.Values.Where(j => !j.Required).ToArray()) Cancel(job);
    }

    public void Dispose()
    {
        lock (jobs)
        {
            closed = true;
            foreach (var job in jobs.Values.ToArray()) Cancel(job);
        }
    }

    internal sealed class Lease(Pixels pixels, Action release) : IDisposable
    {
        private Action? done = release;
        // Completed tasks can stay reachable from a pending publication.
        // Drop the buffer along with the accounting reference.
        private Pixels? buffer = pixels;
        internal Pixels Value => buffer ?? throw new ObjectDisposedException(nameof(Lease));
        public void Dispose()
        {
            buffer = null;
            Interlocked.Exchange(ref done, null)?.Invoke();
        }
    }

    private async Task<Pixels> ReadAsync(ImageSource source, CancellationToken token)
    {
        await using var file = new FileStream(source.Path, FileMode.Open, FileAccess.Read, FileShare.Read,
            1, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (file.Length != source.EncodedBytes) throw new InvalidDataException("Image changed before read");
        var data = GC.AllocateUninitializedArray<byte>((int)file.Length);
        Interlocked.Increment(ref reads);
        await file.ReadExactlyAsync(data, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        Interlocked.Increment(ref decodes);
        return Decode(data, source) with { Source = source.Identity };
    }

    private static unsafe Pixels Decode(byte[] encoded, ImageSource source)
    {
        var (w, h, _) = source.Describe();
        fixed (byte* address = encoded)
        {
            using var stream = SKData.Create((nint)address, encoded.Length);
            using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("Image header");
            if (codec.Info.Width != source.Request.Width || codec.Info.Height != source.Request.Height)
                throw new InvalidDataException("Image dimensions changed");
            var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
            byte[] rgba = GC.AllocateUninitializedArray<byte>(info.BytesSize);
            fixed (byte* src = rgba)
            {
                if (codec.GetPixels(info, (nint)src) != SKCodecResult.Success)
                    throw new InvalidDataException("Incomplete image");
                if (w == info.Width && h == info.Height) return new((uint)w, (uint)h, rgba);
                byte[] scaled = new byte[w * h * 4];
                fixed (byte* dst = scaled)
                {
                    using var original = new SKPixmap(info, (nint)src, info.RowBytes);
                    using var result = new SKPixmap(new(w, h, info.ColorType, info.AlphaType), (nint)dst, w * 4);
                    if (!original.ScalePixels(result, new SKSamplingOptions(SKFilterMode.Linear)))
                        throw new InvalidDataException("Image resize");
                }
                return new((uint)w, (uint)h, scaled);
            }
        }
    }
}
