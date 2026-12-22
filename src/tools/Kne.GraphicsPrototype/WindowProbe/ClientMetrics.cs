// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Kne.GraphicsPrototype.WindowProbe;

// SDL window coordinates and actual framebuffer pixels need not be identical.
// Display scale converts pixels to DIP, not window coordinates to pixels.
internal readonly record struct ClientMetrics(int Width, int Height, int PixelsX, int PixelsY, float Scale)
{
    internal double DipWidth => PixelsX / (double)Scale;
    internal double DipHeight => PixelsY / (double)Scale;
    internal (double X, double Y) ToDip(float x, float y) =>
        (x * DipWidth / Width, y * DipHeight / Height);

    internal static void CheckScaleChange()
    {
        // Only a model check. A single physical display cannot exercise a
        // monitor transition. Include a second density to catch double scaling.
        var normal = new ClientMetrics(768, 432, 768, 432, 1.5f);
        var changed = normal with { Scale = 2 };
        var dense = changed with { Width = 384, Height = 216 };
        if (normal.ToDip(192, 108) != (128, 72) || changed.ToDip(192, 108) != (96, 54) ||
            dense.ToDip(96, 54) != (96, 54))
            throw new InvalidDataException("DPI conversion");
    }
}
