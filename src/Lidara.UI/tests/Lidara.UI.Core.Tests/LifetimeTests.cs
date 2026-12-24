// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using System.Runtime.CompilerServices;
using Xunit;

namespace Lidara.UI.Core.Tests;

public sealed class LifetimeTests : IFrameReceiver
{
    private Action? onFrame;
    void IFrameReceiver.Receive(UiFrame frame) => onFrame?.Invoke();

    private sealed class Model
    {
        public event Action? Changed;
        public void Notify() => Changed?.Invoke();
        public bool FailBinding { get; init; }
        public bool FailCleanup { get; init; }
    }

    private sealed class Subscription(Action release) : IDisposable
    {
        public void Dispose() => release();
    }

    private sealed class Listener : UiComponent<Model>
    {
        public int Calls { get; private set; }
        private void Notify() => Calls++;
        protected override void OnParametersChanged()
        {
            var model = Parameters;
            model.Changed += Notify;
            TrackSubscription(new Subscription(() => model.Changed -= Notify));
            if (model.FailCleanup)
                TrackSubscription(new Subscription(() => throw new IOException("cleanup")));
            if (model.FailBinding) throw new InvalidOperationException("binding");
        }
    }

    private static UiElement Bind(Model model, string key = "model", params UiElement[] children) =>
        UiElement.Create<Listener, Model>(key, model, children);

    private static Listener First(UiRoot root)
    {
        Listener? first = null;
        root.Visit((node, _) => first ??= (Listener)node);
        return Assert.IsType<Listener>(first);
    }

    [Fact]
    public void RebindingAndRemovalReleaseEachSubscriptionOnce()
    {
        var old = new Model();
        var current = new Model();
        using var root = new UiRoot(this);
        root.SetContent(Bind(old));
        var listener = First(root);
        root.SetContent(Bind(old));
        old.Notify();
        Assert.Equal(1, listener.Calls);
        Assert.Equal(0, root.Statistics.SubscriptionsReleased);
        root.SetContent(Bind(current));
        old.Notify();
        Assert.Equal(1, listener.Calls);
        current.Notify();
        Assert.Equal(2, listener.Calls);
        root.SetContent(null);
        root.SetContent(null);
        current.Notify();
        Assert.Equal(2, listener.Calls);
        Assert.Equal(2, root.Statistics.SubscriptionsReleased);
        Assert.Throws<InvalidOperationException>(() => listener.Parameters);
    }

    [Fact]
    public void RemovedModelCanBeCollectedWithRootAndDetachedComponentStillAlive()
    {
        using var root = new UiRoot(this);
        var (model, listener) = Remove(root);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(model.IsAlive);
        GC.KeepAlive(listener);
        GC.KeepAlive(root);
    }

    // Keep references created by the test out of the stack inspected by GC.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference, Listener) Remove(UiRoot root)
    {
        var model = new Model();
        root.SetContent(Bind(model));
        var listener = First(root);
        root.Visit((_, _) => root.SetContent(null));
        return (new WeakReference(model), listener);
    }

    [Fact]
    public void DocumentChangeAndCloseCancelRequestsAfterTraversal()
    {
        using var root = new UiRoot(this);
        var old = root.DocumentLifetime;
        var spec = Bind(new(), "parent", Bind(new(), "child"));
        root.SetContent(spec);
        Assert.False(old.IsCancellationRequested);
        root.ReplaceDocument(spec);
        Assert.True(old.IsCancellationRequested);
        var current = root.DocumentLifetime;
        int visits = 0;
        root.Visit((node, _) =>
        {
            visits++;
            root.Dispose();
            Assert.True(node.IsAttached);
            Assert.False(current.IsCancellationRequested);
        });
        Assert.Equal(2, visits);
        Assert.True(current.IsCancellationRequested);
        Assert.Equal(4, root.Statistics.Detached);
        Assert.Equal(4, root.Statistics.SubscriptionsReleased);
    }

    [Fact]
    public void FailedBindingReleasesNewAndExistingBranchesEvenIfCleanupThrows()
    {
        using var root = new UiRoot(this);
        var model = new Model();
        root.SetContent(Bind(model, "root", Bind(model, "kept"), Bind(model, "removed")));
        var bad = new Model { FailBinding = true, FailCleanup = true };
        var error = Assert.Throws<AggregateException>(() => root.SetContent(
            Bind(model, "root", Bind(model, "kept"), Bind(model, "new"), Bind(bad, "bad"))));
        Assert.Collection(error.InnerExceptions,
            e => Assert.IsType<InvalidOperationException>(e), e => Assert.IsType<IOException>(e));
        Assert.Equal(5, root.Statistics.Detached);
        Assert.Equal(5, root.Statistics.SubscriptionsReleased);
        root.Visit((_, _) => Assert.Fail("Tree should be empty."));
        root.SetContent(Bind(model));
        Assert.True(First(root).IsAttached);
    }

    private sealed class Requester : UiComponent<Action>
    {
        protected override void OnParametersChanged() => Parameters();
    }

    [Fact]
    public void ResponsesFromFailedBindingsCannotRepopulateAnEmptyView()
    {
        using var root = new UiRoot(this);
        UiVersion request = default;
        var bad = UiElement.Create<Requester, Action>("request", () =>
        {
            request = root.Version;
            root.SetContent(Bind(new()));
            throw new IOException();
        });
        Assert.Throws<IOException>(() => root.SetContent(bad));
        root.SetContentIfCurrent(request, Bind(new()));
        Assert.Equal(1, root.Statistics.Rejected);
        Assert.Equal(1, root.Statistics.Created);
        root.Visit((_, _) => Assert.Fail("Unexpected remaining node."));
    }

    [Fact]
    public void FailedVisitDiscardsQueuedMutationsAndPreservesCurrentSubscriptions()
    {
        using var root = new UiRoot(this);
        var model = new Model();
        root.SetContent(Bind(model));
        var listener = First(root);
        var version = root.Version;
        Assert.Throws<IOException>(() => root.Visit((_, _) =>
        {
            root.ReplaceDocument(null);
            throw new IOException();
        }));
        Assert.Equal(version, root.Version);
        Assert.Same(listener, First(root));
        model.Notify();
        Assert.Equal(1, listener.Calls);
    }

    [Fact]
    public void FailedDeliveryDropsQueuedChangesAndSuccessfulDeliveryDefersTheNextFrame()
    {
        using var root = new UiRoot(this);
        var initial = root.Version;
        onFrame = () => { root.SetContent(Bind(new())); throw new IOException(); };
        Assert.Throws<IOException>(() => root.TryPresent());
        Assert.Equal(initial, root.Version);
        Assert.Equal(0, root.Statistics.Created);
        onFrame = () => root.SetContent(Bind(new()));
        Assert.True(root.TryPresent());
        onFrame = null;
        Assert.True(root.TryPresent());
        Assert.False(root.TryPresent());
        Assert.Equal(1, root.Statistics.Created);
    }
}
