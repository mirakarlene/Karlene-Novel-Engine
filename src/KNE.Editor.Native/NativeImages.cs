// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using SkiaSharp;

namespace KNE;

internal static class NativeImages
{
    internal static void WriteIcon(string root,string relative,string target)
    {
        using var image=SKBitmap.Decode(PathSafety.ResolveRelative(root,relative))
            ?? throw new InvalidDataException("Не удалось прочитать иконку проекта.");
        using var scaled=image.Resize(new SKImageInfo(256,256),new SKSamplingOptions(SKFilterMode.Linear));
        using var png=scaled.Encode(SKEncodedImageFormat.Png,100);
        using var file=File.Create(target);
        using var writer=new BinaryWriter(file);
        // A single PNG-backed ICO entry. A zero dimension in this header
        // means 256 pixels and the payload follows the 22-byte directory.
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)1);
        writer.Write(0);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(checked((int)png.Size));
        writer.Write(22);
        png.SaveTo(file);
    }
}
