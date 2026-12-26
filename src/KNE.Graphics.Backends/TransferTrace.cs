// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;

namespace KNE.Graphics.Backends;

// Only the local Skia resolver sees these delegates. The original entry
// point is called exactly once. Keep delegates rooted through GRContext
// disposal and defer checks and file I/O until outside native callbacks.
internal sealed class TransferTrace
{
    private readonly List<Delegate> roots = [];
    private readonly List<(long Frame, string Api, uint Width, uint Height, uint Bytes)> copies = new(256);
    internal long Frame;
    internal int Captures;
    internal int Downloads { get; private set; }
    internal long Parameters;
    private bool suspect;

    internal nint Keep(Delegate callback)
    {
        roots.Add(callback);
        return Marshal.GetFunctionPointerForDelegate(callback);
    }

    internal void Add(string name, uint w, uint h, uint bytesPerPixel)
    {
        if (name is "glReadPixels" or "vkCmdCopyImageToBuffer") Downloads++;
        copies.Add((Frame, name, w, h, w * h * bytesPerPixel));
        suspect |= name is "glReadPixels" or "vkCmdCopyImageToBuffer" || (w >= 1280 && h >= 720);
    }

    internal void Save(string folder, bool verify)
    {
        File.WriteAllLines(Path.Combine(folder, "skia.csv"), copies.Select(c =>
            $"{c.Frame},{c.Api},{c.Width},{c.Height},{c.Bytes}").Prepend("frame,api,width,height,knownBytes"));
        KNE.Graphics.Backends.OutputLog.Write?.Invoke($"skiaCopies={copies.Count} hostReadbacks={Captures} parameterBytes={Parameters}");
        if (suspect || copies.Count == 0 || Captures != (verify ? 10 : 0))
            throw new InvalidDataException("Unexpected transfer trace");
    }
}
