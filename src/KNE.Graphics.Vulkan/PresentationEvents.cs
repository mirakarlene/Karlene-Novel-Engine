// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics.Tracing;

namespace KNE.Graphics.Vulkan;

// CPU observations on the same monotonic clock as the native presenter.
// No pixels, project paths or dialogue content leave the render loop.
[EventSource(Name = "KNE-Graphics-Vulkan")]
internal sealed class PresentationEvents : EventSource
{
    internal static readonly PresentationEvents Log = new();

    [Event(1, Level = EventLevel.Verbose)]
    public void Present(long frame, long publication, long begin, long wait, long acquire,
        long submit, long present, long returned, int image, int images)
        => WriteEvent(1, frame, publication, begin, wait, acquire, submit, present, returned, image, images);
}
