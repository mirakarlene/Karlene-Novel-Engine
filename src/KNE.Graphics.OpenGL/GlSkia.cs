// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using Silk.NET.OpenGL;
using SkiaSharp;

namespace KNE.Graphics.OpenGL;

internal unsafe sealed partial class GlOutput
{
    internal SkiaLayer? Layer { get; init; }
    private bool lost;
    private GlTransfers? transfers;
    private GRGlInterface? functions;
    private GRContext? context2D;
    private GRBackendRenderTarget? borrowed;
    private SKSurface? surface;

    private void EnsureText()
    {
        if (context2D == null)
        {
            plan?.Step("text");
            functions = GRGlInterface.CreateOpenGl(name =>
            {
                var address = window.Resolve(name);
                return Timing == null ? address : (transfers ??= new(Timing.Trace)).Gl(name, address);
            });
            context2D = GRContext.CreateGl(functions) ?? throw new NotSupportedException("Skia GL");
            Sample("skia");
        }
    }

    private void PaintLayer(DrawingFrame frame, int split)
    {
        EnsureText();
        if (surface == null)
        {
            // GL_RGBA8, no MSAA or stencil. Ownership of the FBO and its
            // color texture stays with GlOutput through the last GPU fence.
            borrowed = new GRBackendRenderTarget(width, height, 0, 0, new GRGlFramebufferInfo(framebuffer, 0x8058));
            surface = SKSurface.Create(context2D, borrowed, GRSurfaceOrigin.BottomLeft, SKColorType.Rgba8888)
                ?? throw new NotSupportedException("Skia GL FBO");
        }

        // Neither user of the context can rely on the other's state cache.
        context2D!.ResetContext((uint)0xffffffff);
        Layer!.Draw(context2D, surface!, frame, split);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
        gl.Viewport(0, 0, (uint)width, (uint)height);
        gl.Scissor(0, 0, (uint)width, (uint)height);
        gl.Disable(EnableCap.ScissorTest);
        gl.Disable(EnableCap.FramebufferSrgb);
        gl.Disable(EnableCap.Dither);
        gl.Disable(EnableCap.StencilTest);
        gl.Disable(EnableCap.DepthTest);
        gl.Disable(EnableCap.CullFace);
        gl.ColorMask(true, true, true, true);
        gl.Enable(EnableCap.Blend);
        gl.BlendEquation(BlendEquationModeEXT.FuncAdd);
        gl.BlendFunc(BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindSampler(0, 0);
        gl.BindTexture(TextureTarget.Texture2D, 0);
        gl.BindVertexArray(vao);
        gl.UseProgram(program);
        Check("return from Skia");
    }

    private void ReleaseSkiaTarget()
    {
        if (context2D == null) return;
        // Only at teardown. During rendering, the slot fence covers the
        // background, the Skia calls and the final blit on this context.
        if (!context2D.IsAbandoned) gl.Finish();
        surface?.Dispose();
        borrowed?.Dispose();
        surface = null;
        borrowed = null;
    }

    private void ReleaseSkia()
    {
        ReleaseSkiaTarget();
        context2D?.Dispose();
        functions?.Dispose();
    }
}
