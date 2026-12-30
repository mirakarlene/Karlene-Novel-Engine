// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using KNE.Graphics.Backends;
using Xunit;

namespace Kne.GraphicsPrototype.Tests;

public sealed class DeviceResourcesTests
{
    private const long MiB = 1024 * 1024;
    private static readonly TargetSpec Target = new(512, 512, 1, 0);
    private static TextureRequest Request(long revision, string id = "bg") => new(new(id, revision), 1, 1, default);
    private static readonly Pixels Pixel = new(1, 1, new byte[4]);

    [Fact]
    public void RecycleOnlyOldestMatchingIdleTextureAndPreservePinnedHits()
    {
        using var cache = new DeviceResources(new(Textures: 32, Optional: 8));
        var order = new List<string>();
        var a = Request(1, "a");
        var b = Request(1, "b");
        var c = Request(1, "c");
        var next = Request(1, "next");
        void Show(TextureRequest id, int value) =>
            cache.Replace([id], new Dictionary<Asset, Pixels> { [id.Key] = Pixel },
                _ => new DeviceResources.Entry<int>(value, 4, () => order.Add("destroy " + value)), default);

        Show(a, 1);
        Show(b, 2);
        Assert.False(cache.TryRecycleTexture<int>(4, _ => throw new InvalidOperationException("free capacity")));
        Show(c, 3);
        Assert.False(cache.TryRecycleTexture<int>(8, _ => throw new InvalidOperationException("wrong size")));
        Assert.False(cache.TryRecycleTexture<int>(4, n => n == 2));
        Assert.Empty(order);

        // A later cache hit pins A before the first upload. There is free
        // optional space now, so neither A nor B can be recycled.
        cache.Replace([next, a], new Dictionary<Asset, Pixels> { [next.Key] = Pixel }, _ =>
        {
            Assert.False(cache.TryRecycleTexture<int>(4, _ => true));
            return new DeviceResources.Entry<int>(4, 4, () => order.Add("destroy 4"));
        }, default);
        Assert.Empty(order);
        Assert.True(cache.TryRecycleTexture<int>(4, n => { order.Add("detach " + n); return true; }));
        Assert.Equal(["detach 2", "destroy 2"], order);
        Assert.Equal(12, cache.Stats.Textures);
        Assert.Equal(4, cache.Stats.Idle);
        Assert.Equal(2, cache.Stats.Owners);
        Assert.True(cache.Matches([next, a]));
        cache.Trim(0);
        Assert.Equal(8, cache.Stats.Textures);
        Assert.False(cache.TryRecycleTexture<int>(4, _ => true));
    }

    [Fact]
    public void FailedRecycledUploadLeavesPreviousBindingAndOtherDeviceIntact()
    {
        using var cache = new DeviceResources(new(Textures: 12, Optional: 4));
        using var other = new DeviceResources(new(Textures: 12, Optional: 4));
        var a = Request(1);
        var b = Request(2);
        var c = Request(3);
        int releases = 0;
        foreach (var device in new[] { cache, other })
            foreach (var id in new[] { a, b })
                device.Replace([id], new Dictionary<Asset, Pixels> { [id.Key] = Pixel },
                    _ => new DeviceResources.Entry<int>(1, 4, () => releases++), default);

        Assert.Throws<IOException>(() => cache.Replace<int>([c],
            new Dictionary<Asset, Pixels> { [c.Key] = Pixel }, _ =>
            {
                Assert.True(cache.TryRecycleTexture<int>(4, _ => true));
                throw new IOException("bind failed");
            }, default));
        Assert.Equal(1, releases);
        Assert.True(cache.Matches([b]));
        Assert.False(cache.Contains(a));
        Assert.True(other.Contains(a));
        Assert.Equal(4, cache.Stats.Textures);
        Assert.Equal(8, other.Stats.Textures);
        cache.Dispose();
        other.Dispose();
        Assert.Equal(4, releases);
    }

    [Fact]
    public void RecycleNeverSkipsAnOlderTarget()
    {
        using var cache = new DeviceResources(new(Optional: 8));
        cache.Rent(new TargetSpec(1, 1, 1, 0), () => new DeviceResources.Entry<int>(0, 4, () => { }));
        cache.RetireTargets();
        foreach (var id in new[] { Request(1), Request(2) })
            cache.Replace([id], new Dictionary<Asset, Pixels> { [id.Key] = Pixel },
                _ => new DeviceResources.Entry<int>(1, 4, () => { }), default);
        Assert.False(cache.TryRecycleTexture<int>(4, _ => true));
        Assert.Equal(0, cache.Stats.Evictions);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(64)]
    [InlineData(512)]
    [InlineData(0)]
    public void TexturesAndTargetsShareOptionalBudgetAndRespectPins(int limit)
    {
        long budget = limit == 0 ? long.MaxValue : MiB * limit;
        // Simulate large aligned allocations without allocating half a GiB in CI.
        using var cache = new DeviceResources(new(Textures: 1024 * MiB, Targets: 1024 * MiB, Optional: budget));
        long cost = limit == 0 ? 512 * MiB : budget;
        int retired = 0;
        DeviceResources.Entry<int> Allocate() => new(1, cost, () => retired++);
        var a = Request(1);
        var b = Request(2);
        cache.Replace([a], new Dictionary<Asset, Pixels> { [a.Key] = Pixel }, _ => Allocate(), default);
        cache.Rent(Target, Allocate);
        cache.RetireTargets();
        cache.Replace([b], new Dictionary<Asset, Pixels> { [b.Key] = Pixel }, _ => Allocate(), default);
        Assert.Equal(limit == 0 ? cost * 2 : cost, cache.Stats.Idle);
        Assert.Equal(limit == 0 ? 0 : 1, retired);
        cache.Trim(0);
        Assert.Equal(2, retired);
        Assert.True(cache.Contains(b));
        Assert.False(cache.Contains(a));
        cache.Dispose();
        Assert.Equal(3, retired);
        Assert.Equal(0, cache.Stats.Owners);
    }

    [Fact]
    public void BusyTargetsDoNotAliasAndUsageAndSampleCountMustMatch()
    {
        int count = 0;
        using var cache = new DeviceResources(new(Targets: 2 * MiB));
        DeviceResources.Entry<int> Create() => new(++count, MiB, () => { });
        Assert.Equal(1, cache.Rent(Target, Create));
        Assert.Equal(2, cache.Rent(Target, Create));
        Assert.Throws<ResourceLimit>(() => cache.Rent(Target, Create));
        Assert.Equal(2, count);
        cache.RetireTargets();
        Assert.Equal(1, cache.Rent(Target, Create));
        Assert.Equal(3, cache.Rent(Target with { Usage = 8 }, Create));
        cache.RetireTargets();
        Assert.Throws<ResourceLimit>(() => cache.Rent(Target with { Samples = 4 }, Create));
        Assert.Equal(1, cache.Stats.TargetHits);
        Assert.Equal(2 * MiB, cache.Stats.PeakTargets);
    }

    [Fact]
    public void FailedTransitionLeavesOldTexturePinnedAndDisposesPartialUpload()
    {
        int releases = 0;
        using var cache = new DeviceResources(new(Textures: 8));
        DeviceResources.Entry<int> Upload(Pixels p) => new(1, 4, () => releases++);
        var a = Request(1);
        var b = Request(2);
        var c = Request(2, "actor");
        cache.Replace([a], new Dictionary<Asset, Pixels> { [a.Key] = Pixel }, Upload, default);
        Assert.Throws<ResourceLimit>(() => cache.Replace([b, c],
            new Dictionary<Asset, Pixels> { [b.Key] = Pixel, [c.Key] = Pixel }, Upload, default));
        Assert.True(cache.Matches([a]));
        Assert.False(cache.Contains(b));
        Assert.Equal(1, releases);
        Assert.Equal(4, cache.Stats.Textures);
        cache.Dispose();
        Assert.Equal(2, releases);
    }

    [Fact]
    public void CancellationAfterUploadRollsBackBeforeBinding()
    {
        using var cache = new DeviceResources(new());
        using var stop = new CancellationTokenSource();
        var a = Request(1);
        bool disposed = false;
        DeviceResources.Entry<int> Upload(Pixels p)
        {
            stop.Cancel();
            return new(1,4, () => disposed = true);
        }
        Assert.Throws<OperationCanceledException>(() =>
            cache.Replace([a], new Dictionary<Asset, Pixels> { [a.Key] = Pixel }, Upload, stop.Token));
        Assert.True(disposed);
        Assert.Equal(0, cache.Stats.Textures);
        Assert.False(cache.Matches([a]));
    }

    [Fact]
    public void SnapshotCanAdvanceWithoutReuploadButCannotMixProjects()
    {
        using var cache = new DeviceResources(new());
        var a = Request(1);
        var b = Request(2) with { ContentRevision = 1 };
        var other = b with { Key = b.Key with { Project = "other" } };
        DeviceResources.Entry<int> Upload(Pixels _) => new(42,4, () => { });
        cache.Replace([a], new Dictionary<Asset, Pixels> { [a.Key] = Pixel }, Upload, default);
        var empty = new Dictionary<Asset, Pixels>();
        Assert.Equal(42, cache.Replace([b], empty, Upload, default)[b.Key]);
        Assert.Equal(1, cache.Stats.Uploads);
        Assert.False(cache.Matches([a]));
        Assert.False(cache.Contains(ImageSource.IdentityOf(other)));
        Assert.Throws<InvalidDataException>(() => cache.Replace([b, other], empty, Upload, default));
        Assert.True(cache.Matches([b]));
    }
}
