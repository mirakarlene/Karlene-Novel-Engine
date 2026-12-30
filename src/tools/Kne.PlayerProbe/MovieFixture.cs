// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using SkiaSharp;

namespace Kne.PlayerProbe;

internal static partial class Program
{
    internal static void WriteImages(string dir, bool mixed = false)
    {
        for (int i = 0; i < 20; i++)
        {
            // Include a close but unequal extent and a smaller allocation.
            using var bitmap = mixed && i == 18 ? new SKBitmap(1920,1079)
                : mixed && i == 19 ? new SKBitmap(1280,720) : new SKBitmap(1920,1080);
            bitmap.Erase(new SKColor((byte)(i*11), 86, 164));
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            using var target = File.Open(Path.Combine(dir, $"change{i}.png"), FileMode.CreateNew);
            png.SaveTo(target);
        }
    }

    // One second of indexed MJPEG. Only the test writer depends on the
    // encoder. Playback uses the Media Foundation codecs installed on Windows.
    private static void WriteMovie(string path)
    {
        // Use a non-silent signal so an empty/zero-filled decode cannot pass.
        using (var audio = new BinaryWriter(new FileStream(Path.ChangeExtension(path, ".wav"), FileMode.CreateNew)))
        {
            audio.Write("RIFF"u8);
            audio.Write(16036);
            audio.Write("WAVEfmt "u8);
            audio.Write(16); audio.Write((short)1); audio.Write((short)1);
            audio.Write(8000); audio.Write(16000); audio.Write((short)2); audio.Write((short)16);
            audio.Write("data"u8); audio.Write(16000);
            for (int i = 0; i < 8000; i++)
                audio.Write((short)(2048 * Math.Sin(Math.Tau * 440 * i / 8000)));
        }
        const int width = 160, height = 90, fps = 10;
        using var file = new FileStream(path, FileMode.CreateNew);
        using var writer = new BinaryWriter(file);
        void Four(string text) => writer.Write(System.Text.Encoding.ASCII.GetBytes(text));
        void Numbers(params int[] values) { foreach (var value in values) writer.Write(value); }
        void Chunk(string type, Action data)
        {
            Four(type);
            long start = file.Position;
            writer.Write(0);
            data();
            long end = file.Position;
            file.Position = start;
            writer.Write((int)(end-start-4));
            file.Position = end;
            if (end % 2 == 1) writer.Write((byte)0);
        }

        Chunk("RIFF", () =>
        {
            Four("AVI ");
            Chunk("LIST", () =>
            {
                Four("hdrl");
                Chunk("avih", () => Numbers(100000,1000000,0,16,fps,0,1,64000,width,height,0,0,0,0));
                Chunk("LIST", () =>
                {
                    Four("strl");
                    Chunk("strh", () =>
                    {
                        Four("vids"); Four("MJPG");
                        Numbers(0,0,0,1,fps,0,fps,64000,-1,0,0,width | (height<<16));
                    });
                    Chunk("strf", () =>
                    {
                        Numbers(40,width,height,1 | (24<<16));
                        Four("MJPG");
                        Numbers(width*height*3,0,0,0,0);
                    });
                });
            });
            var index = new List<(int Offset,int Length)>();
            Chunk("LIST", () =>
            {
                long start = file.Position;
                Four("movi");
                using var bitmap = new SKBitmap(width,height);
                for (int i = 0; i < fps; i++)
                {
                    bitmap.Erase(new SKColor((byte)(i*24), 64, 170));
                    using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg,90);
                    index.Add(((int)(file.Position-start),(int)data.Size));
                    Chunk("00dc", () => writer.Write(data.AsSpan()));
                }
            });
            Chunk("idx1", () =>
            {
                foreach (var item in index) { Four("00dc"); Numbers(16,item.Offset,item.Length); }
            });
        });
    }
}
