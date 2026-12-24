// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

namespace Lidara.UI.Core;

/// <summary>A snapshot of one view. Revisions are local to the root that produced it.</summary>
public readonly record struct UiFrame
{
    internal UiFrame(long revision) => Revision = revision;

    /// <summary>Starts at one for the initial empty frame.</summary>
    public long Revision { get; }
}

/// <summary>Receives a complete frame synchronously on the host's UI thread.</summary>
public interface IFrameReceiver
{
    /// <summary>Accept the frame or throw to leave it pending for a retry.</summary>
    void Receive(UiFrame frame);
}

/// <summary>Owns one view on the host's UI thread. The host owns the receiver.</summary>
public sealed class UiRoot(IFrameReceiver receiver) : IDisposable
{
    private IFrameReceiver? target = receiver ?? throw new ArgumentNullException(nameof(receiver));
    private long revision;
    private bool presenting;

    /// <summary>Deliver the initial empty frame once. Returns false when idle.</summary>
    /// <exception cref="ObjectDisposedException">The view has been closed.</exception>
    /// <exception cref="InvalidOperationException">The receiver attempted nested delivery.</exception>
    public bool TryPresent()
    {
        ObjectDisposedException.ThrowIf(target is null, this);
        if (presenting)
            throw new InvalidOperationException("Frame delivery is already in progress.");
        if (revision != 0)
            return false;

        // A callback may fail or close the view. Commit the revision only
        // after successful delivery and never reattach a detached receiver.
        var frame = new UiFrame(1);
        presenting = true;
        try
        {
            target.Receive(frame);
            revision = frame.Revision;
            return true;
        }
        finally
        {
            presenting = false;
        }
    }

    /// <summary>Detach the receiver. An active callback is allowed to finish.</summary>
    public void Dispose() => target = null;
}
