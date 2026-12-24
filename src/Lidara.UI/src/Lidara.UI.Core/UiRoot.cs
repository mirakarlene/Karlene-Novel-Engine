// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

namespace Lidara.UI.Core;

/// <summary>An opaque view identity plus the document generation and content revision.</summary>
public readonly record struct UiVersion
{
    private readonly object owner;

    internal UiVersion(object owner, long generation, long revision) =>
        (this.owner, Generation, Revision) = (owner, generation, revision);

    /// <summary>Changes when another document replaces the current one.</summary>
    public long Generation { get; }

    /// <summary>Monotonic within the view, including across document changes.</summary>
    public long Revision { get; }
}

/// <summary>Lifetime counters for one view.</summary>
/// <param name="Created">New component instances.</param>
/// <param name="Reused">Existing instances matched by key, type and parent.</param>
/// <param name="Updated">Matched instances receiving new parameters.</param>
/// <param name="Detached">Instances removed from the tree.</param>
/// <param name="SubscriptionsReleased">Successful subscription disposals.</param>
/// <param name="Rejected">Stale or foreign content updates discarded.</param>
public readonly record struct UiStatistics(long Created, long Reused, long Updated,
    long Detached, long SubscriptionsReleased, long Rejected);

/// <summary>Receives a complete frame synchronously on the host's UI thread.</summary>
public interface IFrameReceiver
{
    /// <summary>Accept the frame or throw to leave it pending for a retry.</summary>
    void Receive(UiFrame frame);
}

/// <summary>Owns one tree on the host's UI thread. The host owns the receiver.</summary>
public sealed partial class UiRoot(IFrameReceiver receiver) : IDisposable
{
    private readonly object identity = new();
    private IFrameReceiver? target = receiver ?? throw new ArgumentNullException(nameof(receiver));
    private UiComponent? content;
    private long revision = 1, generation = 1, presented;
    private long created, reused, updated, detached, released, rejected;
    private bool busy;
    private CancellationTokenSource? lifetime;
    private Queue<Change>? pending;
    private List<Exception>? errors;

    private readonly record struct Change(UiElement? Content, bool Replace, UiVersion? Expected,
        UiViewport? Viewport = null, bool Lost = false);

    /// <summary>A token safe to hold across an asynchronous operation without retaining the root.</summary>
    public UiVersion Version => new(identity, generation, revision);

    /// <summary>Cancelled on document replacement or view closure. Marshal results to the UI thread.</summary>
    public CancellationToken DocumentLifetime
    {
        get
        {
            ObjectDisposedException.ThrowIf(target == null, this);
            return (lifetime ??= new()).Token;
        }
    }

    private void CancelDocument()
    {
        // Cancellation callbacks may request the new document's token.
        var previous = lifetime;
        lifetime = null;
        if (previous == null) return;
        try { previous.Cancel(); }
        catch (AggregateException error) { RecordError(error); }
        finally { previous.Dispose(); }
    }

    /// <summary>Read the counters without enumerating the tree.</summary>
    public UiStatistics Statistics => new(created, reused, updated, detached, released, rejected);

    /// <summary>Reconcile a description, or clear the current document's tree with null.</summary>
    public void SetContent(UiElement? element) => Request(new(element, false, null));

    /// <summary>Start a new generation. No component state crosses this boundary.</summary>
    public void ReplaceDocument(UiElement? element) => Request(new(element, true, null));

    /// <summary>On the UI thread, apply a completed request only to the same view and version.</summary>
    public void SetContentIfCurrent(UiVersion expected, UiElement? element)
    {
        if (target == null || expected != Version) { rejected++; return; }
        Request(new(element, false, expected));
    }

    private void Request(Change change)
    {
        ObjectDisposedException.ThrowIf(target == null, this);
        if (busy)
        {
            (pending ??= new()).Enqueue(change);
            return;
        }
        busy = true;
        try { Apply(change); }
        finally { Finish(); }
    }

    /// <summary>Visit components in pre-order, starting at depth zero. Writes wait until the visit ends.</summary>
    public void Visit(Action<UiComponent, int> visitor)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        ObjectDisposedException.ThrowIf(target == null, this);
        if (busy) throw new InvalidOperationException("Nested traversal is not supported.");
        busy = true;
        try { if (content != null) Traverse(content, 0, visitor); }
        catch { pending?.Clear(); throw; }
        finally { Finish(); }
    }

    private static void Traverse(UiComponent node, int depth, Action<UiComponent, int> visitor)
    {
        visitor(node, depth);
        foreach (var child in node.Children) Traverse(child, depth + 1, visitor);
    }

    /// <summary>Deliver the latest revision once. Returns false when idle.</summary>
    public bool TryPresent()
    {
        ObjectDisposedException.ThrowIf(target == null, this);
        if (busy) throw new InvalidOperationException("Nested delivery is not supported.");
        if (viewport is { IsEmpty: true } || presented == revision) return false;

        busy = true;
        try
        {
            var frame = BuildFrame();
            target.Receive(frame);
            // Publish geometry only after the receiver accepts the complete frame.
            LastPresented = frame;
            presented = frame.Revision;
            input?.Accept(frame);
            return true;
        }
        catch
        {
            // Discard edits made by a failed delivery. Its revision must be retryable.
            pending?.Clear();
            throw;
        }
        finally { Finish(); }
    }

    internal void RecordError(Exception error) => (errors ??= []).Add(error);
    internal void Released() => released++;
    internal void Detached() => detached++;

    private void Finish()
    {
        try
        {
            // Updates requested by callbacks join the same FIFO. An earlier
            // write may have invalidated a response since it was queued.
            while (target != null && pending != null && pending.TryDequeue(out var next))
            {
                if (next.Expected is { } expected && expected != Version) { rejected++; continue; }
                Apply(next);
            }
        }
        finally
        {
            pending?.Clear();
            if (target == null)
            {
                input?.Reset();
                LastPresented = null;
                textMetrics = null;
                CancelDocument();
                content?.Detach(this);
                content = null;
            }
            busy = false;
            if (errors is { } failures)
            {
                errors = null;
                throw new AggregateException("Component cleanup failed.", failures);
            }
        }
    }

    /// <summary>Close the view. If a traversal is active it finishes before detachment.</summary>
    public void Dispose()
    {
        if (target == null) return;
        target = null;
        if (busy) return;
        busy = true;
        Finish();
    }
}
