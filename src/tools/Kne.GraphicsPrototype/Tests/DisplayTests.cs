// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Player.UI;
using KNE.Rendering;
using Xunit;

namespace Kne.GraphicsPrototype.Tests;

public sealed class DisplayTests
{
    [Fact]
    public void RejectedProjectCannotOpenAnOutput()
    {
        using var display = new SceneDisplay();
        var called = false;
        using var host = new SurfaceHost(new SceneSession(), OutputMode.Auto, (mode, token) =>
        {
            called = true;
            return display.Open(mode, "KNE", 1, 1, token);
        });
        Assert.Throws<NotSupportedException>(() => host.Open(null));
        Assert.False(called);
        Assert.Empty(host.Attempts);
        Assert.Throws<InvalidOperationException>(() => display.Metrics);
    }

    [Fact]
    public void RequireConcreteSelectionBeforeInitializingVideo()
    {
        using var display = new SceneDisplay();
        Assert.Throws<ArgumentOutOfRangeException>(() => display.Open(OutputMode.Auto, "KNE", 1, 1, default));
        Assert.Throws<OperationCanceledException>(() => display.Open(OutputMode.Vulkan, "KNE", 1, 1, new(true)));
        Assert.Throws<InvalidOperationException>(() => display.Metrics);
        display.Dispose();
        Assert.Throws<ObjectDisposedException>(() => display.Open(OutputMode.OpenGL, "KNE", 1, 1, default));
    }

    [Fact]
    public void OnlyBaseProgramsAreEmbedded()
    {
        var assembly = typeof(SceneDisplay).Assembly;
        Assert.Equal(["Scene.frag", "Scene.frag.spv", "Scene.vert", "Scene.vert.spv"],
            assembly.GetManifestResourceNames().Order(StringComparer.Ordinal));
        foreach (var name in new[] { "Scene.frag.spv", "Scene.vert.spv" })
        {
            using var reader = new BinaryReader(assembly.GetManifestResourceStream(name)!);
            Assert.Equal(0x07230203u, reader.ReadUInt32());
        }
    }
}
