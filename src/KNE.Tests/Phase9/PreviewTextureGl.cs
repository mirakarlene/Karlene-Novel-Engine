// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Runtime.InteropServices;
using KNE.Graphics.Abstractions;
using KNE.Graphics.OpenGL;
using Silk.NET.OpenGL;

namespace KNE.Tests.Phase9;

internal sealed unsafe class PreviewTextureGl() : PreviewTexture(OutputMode.OpenGL), IGlTarget
{
    private GL? api;
    private nint device, registration;
    private uint texture, fbo;
    private delegate* unmanaged[Stdcall]<nint, int, nint*, int> acquire, release;
    private delegate* unmanaged[Stdcall]<nint, nint, int> unregister;
    private delegate* unmanaged[Stdcall]<nint, int> close;

    [DllImport("opengl32", ExactSpelling = true)]
    private static extern nint wglGetProcAddress(string name);

    private static void* Resolve(string name)
    {
        var address = wglGetProcAddress(name);
        if (address is 0 or 1 or 2 or 3 or -1) throw new NotSupportedException(name);
        return (void*)address;
    }

    private void Import(GL gl)
    {
        api = gl;
        var open = (delegate* unmanaged[Stdcall]<nint, nint>)Resolve("wglDXOpenDeviceNV");
        close = (delegate* unmanaged[Stdcall]<nint, int>)Resolve("wglDXCloseDeviceNV");
        var register = (delegate* unmanaged[Stdcall]<nint,nint,uint,uint,uint,nint>)Resolve("wglDXRegisterObjectNV");
        unregister = (delegate* unmanaged[Stdcall]<nint,nint,int>)Resolve("wglDXUnregisterObjectNV");
        acquire = (delegate* unmanaged[Stdcall]<nint,int,nint*,int>)Resolve("wglDXLockObjectsNV");
        release = (delegate* unmanaged[Stdcall]<nint,int,nint*,int>)Resolve("wglDXUnlockObjectsNV");
        device = open(Device);
        if (device == 0) throw new NotSupportedException("WGL_NV_DX_interop2 device");
        texture = gl.GenTexture();
        registration = register(device, Texture, texture, (uint)TextureTarget.Texture2D, 1); // WGL_ACCESS_READ_WRITE_NV
        if (registration == 0) throw new NotSupportedException("WGL_NV_DX_interop2 texture");
        fbo = gl.GenFramebuffer();
    }

    public void Copy(GL gl, int width, int height)
    {
        if (registration == 0) Import(gl);
        var item = registration;
        if (acquire(device, 1, &item) == 0) throw new InvalidOperationException("WGL acquire");
        try
        {
            gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, fbo);
            gl.FramebufferTexture2D(FramebufferTarget.DrawFramebuffer, FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2D, texture, 0);
            if (gl.CheckFramebufferStatus(FramebufferTarget.DrawFramebuffer) != GLEnum.FramebufferComplete)
                throw new InvalidOperationException("WGL framebuffer");
            // Flip once while copying from GL's bottom-left framebuffer to
            // the top-down D3D surface. No host pixels are involved.
            int left = Region.X, top = Region.Y, right = left + Region.Width, bottom = top + Region.Height;
            gl.BlitFramebuffer(left, height - bottom, right, height - top, left, bottom, right, top,
                ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Nearest);
        }
        finally
        {
            gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, 0);
            if (release(device, 1, &item) == 0) throw new InvalidOperationException("WGL release");
        }
    }

    protected override void Detach()
    {
        if (fbo != 0) api!.DeleteFramebuffer(fbo);
        if (registration != 0) unregister(device, registration);
        if (texture != 0) api!.DeleteTexture(texture);
        if (device != 0) close(device);
    }
}
#endif
