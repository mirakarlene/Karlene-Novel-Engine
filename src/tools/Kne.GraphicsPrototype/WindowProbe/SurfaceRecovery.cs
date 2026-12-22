// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Kne.GraphicsPrototype.WindowProbe;

internal unsafe sealed partial class GlOutput
{
    internal void Rebuild(int w, int h)
    {
        Current();
        plan?.Step("rebuild");
        if (width == w && height == h) return;
        ReleaseSkiaTarget();
        gl.DeleteFramebuffer(framebuffer);
        gl.DeleteTexture(target);
        plan?.Log.Remove("texture");
        framebuffer = target = 0;
        width = w;
        height = h;
        gl.UseProgram(program);
        gl.Uniform2(Location("p.viewport"), (float)width, (float)height);
        CreateTarget();
    }
}
