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

    // Below 75% of the stage, retain vertical antialiasing even for small
    // ideal-mode text. Use the same cutoff when snapping the baseline.
    internal const float ReducedScale = .75f;

    internal static SKImage? Rasterize(string path, float size, float scale, ushort[] ids, float[] advances,
        int phase, int vertical, SKColor color, float displayScale, SKPointI snapped, out SKPointI offset)
    {
        offset = default;
        if (ids.Length == 0 || ids.Length != advances.Length || !(size * scale is > 0 and <= 256)) return null;
        bool display = displayScale > 0;
        float raster = display ? displayScale : scale;
        if (!(raster * size is > 0 and <= 256)) return null;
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
                float* transform = stackalloc float[6] { raster, 0, 0, raster, 0, 0 };
                const int classic = 2, natural = 4, symmetric = 5;
                int mode = display ? classic :
                    scale >= ReducedScale && size * scale < 18 ? natural : symmetric;
                Run run = new() { Face = face, Size = size, Count = ids.Length, Ids = glyphs, Advances = widths };
                if (((delegate* unmanaged[Stdcall]<nint, Run*, float, void*, int, int, float, float, nint*, int>)
                    Method(factory, 23))(factory, &run, 1, transform, mode, display ? 1 : 0, 0, 0, &analysis) < 0) return null;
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
            if (display)
            {
                // Invert the glyph-to-device transform in float before the
                // fixed-point conversion. Algebraically cancelling the em
                // here can move a step across a 16.16 boundary.
                float toDevice = (1 / (size * raster)) * (size * scale);
                return ProjectDisplay(samples, width, height, 1 / toDevice, snapped, ref offset, color);
            }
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

    // Sample the 3x1 alpha texture at output pixel centres. Keep the two
    // interpolation steps separate so fractional advances round consistently.
    private static SKImage? ProjectDisplay(byte[] source, int w, int h, float ratio, SKPointI origin,
        ref SKPointI offset, SKColor color)
    {
        if (!(ratio is >= .125f and <= 16f)) return null;
        int left = (int)Math.Floor(offset.X / ratio), top = (int)Math.Floor(offset.Y / ratio);
        int width = (int)Math.Ceiling((offset.X + w) / ratio) - left;
        int height = (int)Math.Ceiling((offset.Y + h) / ratio) - top;
        if (width is <= 0 or > 4096 || height is <= 0 or > 512 || width * height > 262144) return null;
        int stepX = (int)(3 * ratio * 65536), stepY = (int)(ratio * 65536);
        int Start(int p, int delta, int edge, int step, int density)
        {
            float shift = (-p * ratio - edge) * density + ratio * density * .5f;
            return (int)(((long)p + delta) * step + (long)(shift * 65536) - 32768);
        }
        int startX = Start(origin.X, left, offset.X, stepX, 3);
        int startY = Start(origin.Y, top, offset.Y, stepY, 1);
        offset = new(left, top);
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var pixels = bitmap.GetPixelSpan();
        int Sample(int x, int y) => (uint)x < w * 3 && (uint)y < h ? source[y * w * 3 + x] : 0;
        static int Interpolate(int a, int b, int t) => a + (((b - a) * (t & 65535)) >> 16);
        for (int j = 0; j < height; j++)
        for (int i = 0; i < width; i++)
        {
            int u = startX + i * stepX, v = startY + j * stepY;
            int x = u >> 16, y = v >> 16;
            int a = Interpolate(Interpolate(Sample(x,y), Sample(x+1,y), u),
                Interpolate(Sample(x,y+1), Sample(x+1,y+1), u), v);
            int k = (j * width + i) * 4;
            int factor = a == 255 ? 256 : a * color.Alpha >> 8;
            pixels[k] = (byte)(color.Blue * factor >> 8);
            pixels[k+1] = (byte)(color.Green * factor >> 8);
            pixels[k+2] = (byte)(color.Red * factor >> 8);
            pixels[k+3] = (byte)a;
        }
        bitmap.SetImmutable();
        return SKImage.FromBitmap(bitmap);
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
