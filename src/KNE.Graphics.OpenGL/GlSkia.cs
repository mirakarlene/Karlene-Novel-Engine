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
    private uint filtered, filteredBuffer;
    private readonly GRBackendRenderTarget?[] borrowed = new GRBackendRenderTarget?[2];
    private readonly SKSurface?[] surfaces = new SKSurface?[2];
    private readonly Dictionary<Asset,SKImage> imported = [];

    private void ClearImports()
    {
        foreach (var image in imported.Values) image.Dispose();
        imported.Clear();
    }

    private SKImage Import(Asset asset)
    {
        if (imported.TryGetValue(asset,out var image)) return image;
        var texture = images[asset];
        using var native = new GRBackendTexture((int)texture.Width,(int)texture.Height,false,
            new GRGlTextureInfo((uint)TextureTarget.Texture2D,texture.Id,(uint)InternalFormat.Rgba8));
        return imported[asset] = SKImage.FromTexture(context2D!,native,GRSurfaceOrigin.TopLeft,
            SKColorType.Rgba8888,SKAlphaType.Premul) ?? throw new OutputFault("texture","Skia GL import");
    }

    private void EnsureFiltered()
    {
        if (filteredBuffer != 0) return;
        filtered = Resources.Rent(new((uint)width,(uint)height,(uint)InternalFormat.Rgba8,0),
            () => Texture((uint)width,(uint)height,null));
        gl.BindTexture(TextureTarget.Texture2D,0);
        filteredBuffer = gl.GenFramebuffer();
        gl.BindFramebuffer(FramebufferTarget.Framebuffer,filteredBuffer);
        gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,FramebufferAttachment.ColorAttachment0,TextureTarget.Texture2D,filtered,0);
        if (gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete)
            throw new OutputFault("filter","GL filter framebuffer");
    }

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

    private void PaintLayer(DrawingFrame frame, int start, int end, int index)
    {
        EnsureText();
        uint buffer = index == 0 ? framebuffer : filteredBuffer;
        try
        {
            context2D!.ResetContext(uint.MaxValue);
            borrowed[index] ??= new GRBackendRenderTarget(width,height,0,0,new GRGlFramebufferInfo(buffer,0x8058));
            var surface = surfaces[index] ??= SKSurface.Create(context2D,borrowed[index]!,GRSurfaceOrigin.BottomLeft,SKColorType.Rgba8888)
                ?? throw new NotSupportedException("Skia GL FBO");
            Layer!.Draw(context2D,surface,frame,start,end,Import,Resources);
        }
        finally { RestoreState(buffer); }
    }

    private void RestoreState(uint buffer)
    {
        // Ganesh and the native pipeline maintain independent state caches.
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, buffer);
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
        if (context2D == null && filteredBuffer == 0) return;
        // Only at teardown. During rendering, the slot fence covers the
        // background, the Skia calls and the final blit on this context.
        if (!lost && context2D?.IsAbandoned == false) gl.Finish();
        ClearImports();
        foreach (var surface in surfaces) surface?.Dispose();
        foreach (var target in borrowed) target?.Dispose();
        Array.Clear(surfaces);
        Array.Clear(borrowed);
        if (!lost && filteredBuffer != 0) gl.DeleteFramebuffer(filteredBuffer);
        filteredBuffer = filtered = 0;
    }

    private void ReleaseSkia()
    {
        ReleaseSkiaTarget();
        Resources.ReleaseScratch();
        context2D?.Dispose();
        functions?.Dispose();
    }
}
