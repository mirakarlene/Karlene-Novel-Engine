// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace KNE;

/// <summary>Converts a frozen WPF texture once; native frames reuse the immutable premultiplied pixels.</summary>
internal static class GraphicsTextures
{
    private static readonly ConditionalWeakTable<BitmapSource, GraphicsTexture> cache = new();
    private static long nextId;
    internal static void Clear() => cache.Clear();
    // The caller owns the buffer and may reuse it after the render that consumes this revision.
    internal static GraphicsTexture Snapshot(int width, int height, byte[] pixels, GraphicsTexture? previous = null) =>
        previous is { } source && source.Width == width && source.Height == height
            ? source with { Pixels = pixels, Revision = source.Revision + 1 }
            : new(Interlocked.Increment(ref nextId), width, height, pixels);
    internal static GraphicsTexture Get(BitmapSource source) => cache.GetValue(source, image =>
    {
        using var timing = RuntimeProfile.Measure("texture.wpf.copy", bytes: (long)image.PixelWidth * image.PixelHeight * 4);
        BitmapSource bitmap = image.Format == PixelFormats.Pbgra32 ? image : new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0);
        var bytes = new byte[checked(bitmap.PixelWidth * bitmap.PixelHeight * 4)]; bitmap.CopyPixels(bytes, bitmap.PixelWidth * 4, 0);
        return Snapshot(bitmap.PixelWidth, bitmap.PixelHeight, bytes);
    });
}
