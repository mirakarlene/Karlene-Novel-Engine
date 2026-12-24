// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using SkiaSharp;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe partial class SceneProbe
{
    // One capture on explicit save. Take the last unobscured stage, excluding
    // window borders, letterboxing and the slot browser itself.
    private static byte[] CaptureSlot(RecoveryWindow window)
    {
        var frame = window.Last!;
        var scene = frame.Projection.Pixels(new(0,0,1280,720));
        using var source = SKImage.FromPixelCopy(new SKImageInfo(frame.Width,frame.Height,
            SKColorType.Bgra8888,SKAlphaType.Premul),window.Pixels!);
        using var surface = SKSurface.Create(new SKImageInfo(320,180,SKColorType.Rgba8888,SKAlphaType.Opaque));
        surface.Canvas.DrawImage(source,SKRect.Create((float)scene.X,(float)scene.Y,(float)scene.Width,(float)scene.Height),
            SKRect.Create(320,180),new SKSamplingOptions(SKFilterMode.Linear));
        using var image = surface.Snapshot();
        using var bytes = image.Encode(SKEncodedImageFormat.Png,100);
        return bytes.ToArray();
    }

    private static Pixels DecodeSlot(byte[] bytes)
    {
        using var input = new SKMemoryStream(bytes);
        using var codec = SKCodec.Create(input);
        if (codec == null || codec.EncodedFormat != SKEncodedImageFormat.Png || codec.Info.Width != 320 ||
            codec.Info.Height != 180) throw new InvalidDataException("Invalid slot preview");
        using var bitmap = SKBitmap.Decode(codec,new SKImageInfo(320,180,SKColorType.Rgba8888,SKAlphaType.Premul));
        return new(320,180,bitmap?.Bytes ?? throw new InvalidDataException("Corrupt slot preview"));
    }
}
