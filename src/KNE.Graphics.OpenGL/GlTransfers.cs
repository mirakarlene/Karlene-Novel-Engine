// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;

namespace KNE.Graphics.OpenGL;

internal sealed class GlTransfers(TransferTrace trace)
{
    // OpenGL core transfer functions in the pinned Skia backend. Unknown
    // formats retain the area and report zero known payload bytes.
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void Tex(uint target, int level, int a, int b, int c, int d, uint format, uint type, nint pixels);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void Read(int x, int y, int w, int h, uint format, uint type, nint pixels);

    internal nint Gl(string name, nint address)
    {
        if (address == 0) return 0;
        if (name == "glReadPixels")
        {
            var call = Marshal.GetDelegateForFunctionPointer<Read>(address);
            return trace.Keep(new Read((x, y, w, h, format, type, data) =>
            {
                trace.Add(name, (uint)w, (uint)h, 0);
                call(x, y, w, h, format, type, data);
            }));
        }
        if (name is not ("glTexSubImage2D" or "glTexImage2D")) return address;
        var tex = Marshal.GetDelegateForFunctionPointer<Tex>(address);
        return trace.Keep(new Tex((target, level, a, b, c, d, format, type, data) =>
        {
            bool sub = name == "glTexSubImage2D";
            if (sub || data != 0)
                trace.Add(name, (uint)(sub ? c : b), (uint)(sub ? d : c),
                    type != 0x1401 ? 0u : format switch { 0x1903 or 0x1906 => 1u, 0x1908 or 0x80e1 => 4u, _ => 0u });
            tex(target, level, a, b, c, d, format, type, data);
        }));
    }
}
