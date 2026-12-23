// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Tests.Phase4;
using Xunit;

namespace KNE.Tests.Phase6;

public sealed class LiveGraphicsTests
{
    private sealed class SessionTheoryAttribute : TheoryAttribute
    {
        public SessionTheoryAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KNE_LIVE_PROBE")))
                Skip = "Run Test-Live.ps1 with the GPU probe and the shared renderer.";
        }
    }

    [Fact]
    public async Task UnsavedFrameUsesLocalSource()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await PresentationTransport.LocalFrameAsync(limit.Token);
    }

    [SessionTheory]
    [InlineData("vk")]
    [InlineData("gl")]
    [InlineData("auto")]
    [InlineData("reserve")]
    [InlineData("both")]
    public async Task PlayerAndLocalPreview(string mode)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        await PresentationTransport.RunGraphicsAsync(mode, Environment.GetEnvironmentVariable("KNE_LIVE_PROBE")!, timeout.Token,full:true);
    }
}
