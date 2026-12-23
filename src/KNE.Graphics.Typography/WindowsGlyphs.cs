// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using System.Runtime.InteropServices;
using SkiaSharp;

namespace KNE.Graphics.Typography;

// Only rasterize the selected HarfBuzz glyphs. Do not ask the OS to resolve
// fonts, reshape a string or render a window. The caller owns the Skia image.
internal static unsafe partial class WindowsGlyphs
{
    [LibraryImport("dwrite.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int DWriteCreateFactory(uint type, Guid* iid, nint* result);

    // DWRITE_GLYPH_RUN and RECT, using native pointer alignment (dwrite.h).
    [StructLayout(LayoutKind.Sequential)]
    private struct Run
    {
        public nint Face;
        public float Size;
        public int Count;
        public ushort* Ids;
        public float* Advances;
        public void* Offsets;
        public int Sideways, Bidi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { public int Left, Top, Right, Bottom; }

    // Base interfaces only. Slot numbers include the three IUnknown entries.
    private static nint Method(nint self, int slot) => (*(nint**)self)[slot];

    private static void Release(nint obj)
    {
        if (obj != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Method(obj, 2))(obj);
    }

    internal static SKImage? Rasterize(string path, float size, float scale, ushort[] ids, float[] advances,
        int phase, int vertical, SKColor color, out SKPointI offset)
    {
        offset = default;
        if (ids.Length == 0 || ids.Length != advances.Length || !(size * scale is > 0 and <= 256)) return null;
        Guid iid = new("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");
        nint factory = 0, file = 0, face = 0, analysis = 0;
        try
        {
            if (DWriteCreateFactory(0, &iid, &factory) < 0) return null;
            // IDWriteFactory::CreateFontFileReference and CreateFontFace.
            // Single-face TrueType only. Unsupported files stay on Skia.
            fixed (char* name = path)
                if (((delegate* unmanaged[Stdcall]<nint, char*, void*, nint*, int>)Method(factory, 7))
                    (factory, name, null, &file) < 0) return null;
            if (((delegate* unmanaged[Stdcall]<nint, int, int, nint*, int, int, nint*, int>)Method(factory, 9))
                (factory, 1, 1, &file, 0, 0, &face) < 0) return null;

            // IDWriteFactory::CreateGlyphRunAnalysis. Pass the original
            // em and scale independently. NATURAL keeps small stems crisp,
            // NATURAL_SYMMETRIC smooths larger runs in both directions.
            // Use one physical-size policy on both backends. Footer runs
            // just above 17 px still need NATURAL on a 150% display.
            // Keep the fractional origin out of hinting.
            fixed (ushort* glyphs = ids)
            fixed (float* widths = advances)
            {
                float* transform = stackalloc float[6] { scale, 0, 0, scale, 0, 0 };
                Run run = new() { Face = face, Size = size, Count = ids.Length, Ids = glyphs, Advances = widths };
                if (((delegate* unmanaged[Stdcall]<nint, Run*, float, void*, int, int, float, float, nint*, int>)
                    Method(factory, 23))(factory, &run, 1, transform, size * scale < 18 ? 4 : 5, 0, 0, 0, &analysis) < 0) return null;
            }

            // IDWriteGlyphRunAnalysis::GetAlphaTextureBounds, CreateAlphaTexture.
            // Bound transient CPU memory before requesting the 3x1 texture.
            Bounds box;
            if (((delegate* unmanaged[Stdcall]<nint, int, Bounds*, int>)Method(analysis, 3))
                (analysis, 1, &box) < 0) return null;
            long w = (long)box.Right - box.Left, h = (long)box.Bottom - box.Top;
            if (w is <= 0 or > 4092 || h is <= 0 or > 510 || (w + 4) * (h + 2) > 262144) return null;
            // The outer texels must stay transparent when Skia samples
            // across a glyph edge at another DPI. Horizontal subpixel
            // interpolation can also consume one column of this padding.
            box.Left -= 2;
            box.Right += 2;
            box.Top--;
            box.Bottom++;
            int width = (int)w + 4, height = (int)h + 2;
            var samples = new byte[width * height * 3];
            fixed (byte* pixels = samples)
                if (((delegate* unmanaged[Stdcall]<nint, int, Bounds*, byte*, int, int>)Method(analysis, 4))
                    (analysis, 1, &box, pixels, samples.Length) < 0) return null;
            offset = new(box.Left, box.Top);
            return Filter(samples, width, height, phase, vertical, color);
        }
        finally
        {
            Release(analysis);
            Release(face);
            Release(file);
            Release(factory);
        }
    }

    private static readonly byte[] Contrast = Enumerable.Range(0, 256)
        .Select(a => (byte)Math.Round(1.5 * a / (1 + a / 510.0))).ToArray();

    private static SKImage Filter(byte[] samples, int width, int height, int phase, int vertical, SKColor color)
    {
        // Grayscale WPF samples the centre subpixel shifted by the fractional
        // origin. Enhance contrast BEFORE interpolation. One empty pixel at
        // each end keeps neighbouring rows independent even at half a pixel.
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var bytes = bitmap.GetPixelSpan();
        int shift = 1 - (phase >> 16), weight = phase & 65535;
        int Horizontal(int k) => (Contrast[samples[k]] * (65536 - weight) +
            Contrast[samples[k - 1]] * weight) >> 16;
        int next = Math.Sign(vertical) * width * 3;
        for (int i = 0; i < width * height; i++)
        {
            int k = i * 3 + shift;
            int a = 0;
            if (i % width != 0)
            {
                a = Horizontal(k);
                if (vertical != 0)
                {
                    int other = (uint)(k + next) < samples.Length ? Horizontal(k + next) : 0;
                    a += (other - a) * Math.Abs(vertical) >> 16;
                }
            }
            // Match the integer premultiplication of the reference software
            // text painter. Fully covered pixels keep the exact brush colour.
            int factor = a == 255 ? 256 : a * color.Alpha >> 8;
            bytes[4*i] = (byte)(color.Blue * factor >> 8);
            bytes[4*i+1] = (byte)(color.Green * factor >> 8);
            bytes[4*i+2] = (byte)(color.Red * factor >> 8);
            bytes[4*i+3] = (byte)a;
        }
        bitmap.SetImmutable();
        return SKImage.FromBitmap(bitmap);
    }
}
