// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE.Graphics.OpenGL;

internal unsafe sealed partial class GlOutput
{
    public void Rebuild(int w, int h, OutputLoss loss)
    {
        if (w <= 0 || h <= 0) throw new ArgumentOutOfRangeException(nameof(w));
        if (loss == OutputLoss.Device) throw new InvalidOperationException("Context must be replaced");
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
        if (program != 0)
        {
            gl.UseProgram(program);
            gl.Uniform2(Location("p.viewport"), (float)width, (float)height);
        }
        CreateTarget();
        Info = Info with { Width = w, Height = h };
    }
}
