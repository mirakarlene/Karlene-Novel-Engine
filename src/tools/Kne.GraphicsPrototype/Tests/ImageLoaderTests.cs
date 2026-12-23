// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using KNE.Graphics.Backends;
using Xunit;

namespace Kne.GraphicsPrototype.Tests;

public sealed class ImageLoaderTests
{
    private static ImageSource Source(string id = "bg", long revision = 1, string quality = "original",
        string project = "p") => new(new(new(id, revision, project, quality), 4, 4, default),
        Path.Combine(AppContext.BaseDirectory, "inputs", "C", "game", "bg.png"), 166);

    [Theory]
    [InlineData("original", 4)]
    [InlineData("half", 2)]
    [InlineData("quarter", 1)]
    public async Task DecodeOnceForOverlappingRequestsAndReleaseExactlyOnce(string quality, int width)
    {
        using var loader = new ImageLoader(new());
        var source = Source(quality: quality);
        using var first = await loader.LoadAsync(source, default);
        using var second = await loader.LoadAsync(source, default);
        Assert.Same(first.Value, second.Value);
        Assert.Equal(width * width * 4, first.Value.Rgba.Length);
        using var cache = new DeviceResources(new());
        var decoded = new Dictionary<Asset, Pixels> { [source.Request.Key] = first.Value };
        cache.Replace(DeviceResources.Describe(decoded), decoded, p => new DeviceResources.Entry<int>(1, p.Rgba.Length, () => { }), default);
        Assert.True(cache.Contains(source.Identity));
        Assert.Equal(1, loader.Stats.Reads);
        Assert.Equal(1, loader.Stats.Decodes);
        first.Dispose();
        first.Dispose();
        Assert.Throws<ObjectDisposedException>(() => first.Value);
        Assert.Equal(source.Describe().Reservation, loader.Stats.Reserved);
        second.Dispose();
        Assert.Equal(0, loader.Stats.Reserved);
    }

    [Fact]
    public async Task ACancelledWaiterCannotCancelTheOtherWindow()
    {
        var gate = new TaskCompletionSource<Pixels>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var loader = new ImageLoader(new(Queue: 230, Workers: 1), (_, ct) => gate.Task.WaitAsync(ct));
        using var stop = new CancellationTokenSource();
        var a = loader.LoadAsync(Source(), stop.Token, prefetch: true);
        var b = loader.LoadAsync(Source(), default);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => a);
        await Assert.ThrowsAsync<ResourceLimit>(() => loader.LoadAsync(Source(project: "b"), default));
        gate.SetResult(new(4,4,new byte[64]));
        using var result = await b;
        Assert.Equal(230, loader.Stats.Peak);
        Assert.Equal(1, loader.Stats.Busiest);
    }

    [Fact]
    public async Task AdmissionAndCancellationCoverQueuedAndRunningJobs()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var loader = new ImageLoader(new(Queue: 460, Workers: 1), async (_, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        });
        var a = loader.LoadAsync(Source(), default, true);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var b = loader.LoadAsync(Source(revision: 2), default, true);
        await Assert.ThrowsAsync<ResourceLimit>(() => loader.LoadAsync(Source("c"), default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => a);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => b);
        Assert.Equal(1, loader.Stats.Busiest);
        Assert.Equal(0, loader.Stats.Reserved);
        Assert.Equal(0, loader.Stats.Jobs);
    }

    [Fact]
    public async Task InvalidSizeOrCorruptImageDoesNotPoisonRetry()
    {
        using var loader = new ImageLoader(new());
        var s = Source();
        await Assert.ThrowsAsync<OverflowException>(() => loader.LoadAsync(s with
            { Request = s.Request with { Width = int.MaxValue } }, default));
        await Assert.ThrowsAsync<InvalidDataException>(() => loader.LoadAsync(s with
            { Request = s.Request with { Format = new(PixelEncoding.Linear16F, default) } }, default));
        Assert.Equal(0, loader.Stats.Reads);
        var bad = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(bad, new byte[166]);
            await Assert.ThrowsAsync<InvalidDataException>(() => loader.LoadAsync(s with { Path = bad }, default));
            await Assert.ThrowsAsync<InvalidDataException>(() => loader.LoadAsync(s with
                { Request = s.Request with { Width = 5 } }, default));
            Assert.Equal(0, loader.Stats.Reserved);
            using var valid = await loader.LoadAsync(s, default);
            Assert.Equal(64, valid.Value.Rgba.Length);
        }
        finally { File.Delete(bad); }
    }

    [Fact]
    public async Task ClosingAClientCancelsOutstandingWorkAndRefusesNewRequests()
    {
        var gate = new TaskCompletionSource<Pixels>();
        using var loader = new ImageLoader(new(), (_, ct) => gate.Task.WaitAsync(ct));
        var pending = loader.LoadAsync(Source(), default);
        loader.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(0, loader.Stats.Reserved);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => loader.LoadAsync(Source(), default));
    }
}
