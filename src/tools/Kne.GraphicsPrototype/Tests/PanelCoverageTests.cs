// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Backends;
using Xunit;

namespace Kne.GraphicsPrototype.Tests;

public sealed class PanelCoverageTests
{
    [Theory]
    [InlineData(8.375, .75, 23)]
    [InlineData(16.5, 1, 39)]
    [InlineData(32, 2, 69)]
    public void RingAndFillExcludeEachOtherAndLeaveOneStretchableTexel(double radius, double thickness, int side)
    {
        // This checks the small mask only. No driver or native Skia surface
        // is needed to exercise the scan converter on a build agent.
        var (ring,fill) = PanelGrid.Rasterize(0,0,side,side,radius,thickness,side);
        int middle = side/2;
        Assert.Equal(0,ring[0]+fill[0]);
        Assert.Equal(64,fill[middle*side+middle]);
        Assert.Equal((int)(64*Math.Min(1,thickness)),ring[middle]);
        Assert.Equal(64,ring[middle]+fill[middle]);
        for (int i=0;i<side;i++)
        {
            foreach (int d in new[] { -1, 1 })
            {
                Assert.Equal(ring[middle*side+i],ring[(middle+d)*side+i]);
                Assert.Equal(fill[i*side+middle],fill[i*side+middle+d]);
            }
        }
        for (int i=0;i<ring.Length;i++) Assert.InRange(ring[i]+fill[i],0,64);
    }

    [Fact]
    public void DpiRoundingLeavesTheAuthoredInteriorIndependentOfThePen()
    {
        const double border = 2d / 1.5;
        var uniform = PanelGrid.Rasterize(0,0,23,23,8 + border/2,border,23);
        var authored = PanelGrid.Rasterize(0,0,23,23,8 + border/2,border,23,7.5);
        Assert.Equal(uniform.Ring, authored.Ring);
        Assert.NotEqual(uniform.Fill, authored.Fill);
        Assert.Equal(uniform.Fill[23 + 11], authored.Fill[23 + 11]);
        Assert.True(authored.Fill.Sum(n => (int)n) < uniform.Fill.Sum(n => (int)n));
    }

    [Fact]
    public void FractionalContoursUseHalfOpenEighthPixelSpans()
    {
        const int side = 23;
        var (ring,fill) = PanelGrid.Rasterize(.125f,.375f,22.75f,22.5f,8.375,.75,side);
        Assert.Equal(40,ring[11]);
        Assert.Equal(8,ring[side+11]);
        Assert.Equal(56,fill[side+11]);
        Assert.Equal(32,ring[22*side+11]);
        Assert.Equal(48,ring[11*side]);
        Assert.Equal(8,fill[11*side]);
    }
}
