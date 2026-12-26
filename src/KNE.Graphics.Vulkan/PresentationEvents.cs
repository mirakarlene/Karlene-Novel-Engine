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

    [Event(2, Level = EventLevel.Verbose)]
    public void Request(long generation, long id, long frame, long enter)
        => WriteEvent(2, generation, id, frame, enter);

    [Event(3, Level = EventLevel.Verbose)]
    public void Feedback(long generation, long id, long domain, long domainId, long queueEnd, long firstPixel,
        long propertiesVersion, long domainsVersion, long received)
        => WriteEvent(3, generation, id, domain, domainId, queueEnd, firstPixel, propertiesVersion, domainsVersion, received);

    [Event(4, Level = EventLevel.Verbose)]
    public void Surface(long generation, long status, long stages, long domain, long domainId,
        long duration, long interval, long version, long at)
        => WriteEvent(4, generation, status, stages, domain, domainId, duration, interval, version, at);

    [Event(5, Level = EventLevel.Verbose)]
    public void Clock(long generation, long domains, long domainId, long qpc, long queue, long pixel, long deviation, long duration)
        => WriteEvent(5, generation, domains, domainId, qpc, queue, pixel, deviation, duration);
}
