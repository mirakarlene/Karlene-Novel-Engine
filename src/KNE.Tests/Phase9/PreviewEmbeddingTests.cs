// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Windows.Interop;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Tests.Phase8;
using Xunit;
using GpuImage = KNE.Graphics.Abstractions.Image;

namespace KNE.Tests.Phase9;

// This interop probe needs a D3D11-compatible display adapter and optional
// vendor extensions. The general GPU suite also runs on other hardware.
public sealed class EmbeddingTheoryAttribute : TheoryAttribute
{
    public EmbeddingTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("KNE_GPU_TEST") != "1" ||
            Environment.GetEnvironmentVariable("KNE_EMBEDDING_TEST") != "1")
            Skip = "The Windows embedding probe requires KNE_GPU_TEST=1 and KNE_EMBEDDING_TEST=1";
    }
}

public sealed partial class PreviewEmbeddingTests
{
    private static PreviewTexture Shared(OutputMode api) => api switch
    {
        OutputMode.Vulkan => new PreviewTextureVulkan(),
        OutputMode.OpenGL => new PreviewTextureGl(),
        _ => throw new ArgumentOutOfRangeException(nameof(api))
    };

    private static readonly Asset Source = new("preview", 1);

    private static DrawingFrame Frame(int w, int h, int revision = 1)
    {
        var key = Source with { Revision = revision };
        var request = new TextureRequest(key, w, h, default);
        var resources = ResourceTable.Empty with { Revision = revision, Textures = ResourceTable.Empty.Textures.Add(key, request) };
        Rect bounds = new(0, 0, w, h);
        return new DrawingFrame(new(1,1,1,1), new(0,0,1,1), default,
            FramePlan.Compose([new(bounds, bounds, new GpuImage(key))], resources)) { Width = w, Height = h };
    }

    [EmbeddingTheory]
    [InlineData(OutputMode.Vulkan)]
    [InlineData(OutputMode.OpenGL)]
    public Task SharedTexturePreservesOrientationAndChannels(OutputMode api) => LidaraPumpTests.OnVideoThread(() =>
    {
        using var host = new HwndSource(new HwndSourceParameters("embedding", 256, 128)
            { WindowStyle = unchecked((int)0x80000000), PositionX = 0, PositionY = 0 });
        const int w = 256, h = 128;
        var pixels = new byte[w * h * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = (byte)(i / 4);
            pixels[i + 1] = (byte)(i / (4 * w));
            pixels[i + 2] = 77;
            pixels[i + 3] = 255;
        }

        var target = Shared(api);
        using var display = new SceneDisplay { Probe = target };
        using var gpu = display.Open(api, "bootstrap", w, h, default, [new(Source, w, h, pixels)], hidden: true);
        using (target)
        {
            target.Attach(host.Handle, w, h);
            var frame = Frame(w, h);
            for (int i = 0; i < 3; i++) target.Present(() => gpu.Present(frame));
            var result = target.ReadPixels();
            for (int i = 0; i < pixels.Length; i += 4)
                (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
            Assert.Equal(pixels, result);
            Assert.Equal(3, target.Copies);
        }
        return Task.CompletedTask;
    });
}
#endif
