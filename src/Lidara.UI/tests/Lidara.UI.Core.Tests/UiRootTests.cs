// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using System.Runtime.CompilerServices;
using Xunit;

namespace Lidara.UI.Core.Tests;

public sealed class UiRootTests
{
    private sealed class Recorder : IFrameReceiver, IDisposable
    {
        public List<UiFrame> Frames { get; } = [];
        public Action? OnFrame { get; set; }
        public bool Disposed { get; private set; }

        public void Receive(UiFrame frame)
        {
            Frames.Add(frame);
            OnFrame?.Invoke();
        }

        public void Dispose() => Disposed = true;
    }

    [Fact]
    public void ReceiverIsRequired() => Assert.Throws<ArgumentNullException>(() => new UiRoot(null!));

    [Fact]
    public void IndependentViewsCanShareAHostWithoutOwningIt()
    {
        using var output = new Recorder();
        using var first = new UiRoot(output);
        using var second = new UiRoot(output);
        Assert.True(first.TryPresent());
        for (int i = 0; i < 120; i++) Assert.False(first.TryPresent());
        Assert.Equal(1, Assert.Single(output.Frames).Revision);
        first.Dispose();
        first.Dispose();
        Assert.Throws<ObjectDisposedException>(() => first.TryPresent());
        Assert.False(output.Disposed);
        Assert.True(second.TryPresent());
        Assert.Equal(2, output.Frames.Count);
        Assert.Equal(output.Frames[0], output.Frames[1]);
    }

    [Fact]
    public void FailedDeliveryRetriesTheSameRevision()
    {
        using var output = new Recorder { OnFrame = () => throw new IOException() };
        using var root = new UiRoot(output);
        Assert.Throws<IOException>(() => root.TryPresent());
        output.OnFrame = null;
        Assert.True(root.TryPresent());
        Assert.False(root.TryPresent());
        Assert.Equal(2, output.Frames.Count);
        Assert.Equal(output.Frames[0], output.Frames[1]);
    }

    [Fact]
    public void CallbackCanCloseButCannotReenterTheView()
    {
        using var output = new Recorder();
        using var root = new UiRoot(output);
        output.OnFrame = () =>
        {
            Assert.Throws<InvalidOperationException>(() => root.TryPresent());
            root.Dispose();
        };
        Assert.True(root.TryPresent());
        Assert.Throws<ObjectDisposedException>(() => root.TryPresent());
        Assert.Single(output.Frames);
    }

    [Fact]
    public void ClosingReleasesReceiverWhileRootIsStillReferenced()
    {
        var (root, output) = Detach();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(output.IsAlive);
        GC.KeepAlive(root);
    }

    // Keep the receiver's last strong local out of the collecting stack frame.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (UiRoot, WeakReference) Detach()
    {
        var output = new Recorder();
        using var root = new UiRoot(output);
        root.TryPresent();
        return (root, new WeakReference(output));
    }
}
