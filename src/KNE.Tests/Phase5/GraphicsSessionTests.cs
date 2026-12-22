// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Tests.Phase4;
using Xunit;

namespace KNE.Tests.Phase5;

public sealed class GraphicsSessionTests
{
    private sealed class SessionTheoryAttribute : TheoryAttribute
    {
        public SessionTheoryAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KNE_SESSION_PROBE")))
                Skip = "Run Test-Sessions.ps1 with the GPU probe and compiled control shaders.";
        }
    }

    [SessionTheory]
    [InlineData("vk")]
    [InlineData("gl")]
    [InlineData("auto")]
    [InlineData("reserve")]
    public async Task PlayerAndLocalPreview(string mode)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        await PresentationTransport.RunGraphicsAsync(mode, Environment.GetEnvironmentVariable("KNE_SESSION_PROBE")!, timeout.Token);
    }
}
