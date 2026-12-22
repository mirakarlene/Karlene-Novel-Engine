// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using SDL;
using static SDL.SDL3;
using Silk.NET.OpenGL;
using SkiaSharp;
using Veldrid;
using Veldrid.OpenGL;

namespace Kne.GraphicsPrototype.WindowProbe;

internal unsafe sealed partial class GlOutput : IOutput
{
    private readonly SDL_Window* window;
    private readonly SDL_GLContextState* context;
    private readonly GL gl;
    private bool sample = Program.SampleColor;
    private int width, height;
    private readonly FaultPlan? plan;

    internal GlOutput(SDL_Window* window, int width, int height, FaultPlan? plan = null)
    {
        this.plan = plan;
        plan?.Step("context");
        this.window = window;
        this.width = width;
        this.height = height;
        context = SDL_GL_CreateContext(window);
        Program.Require(context != null, "GL context");
        plan?.Log.Add("context");
        try
        {
            Current();
            gl = GL.GetApi(name => SDL_GL_GetProcAddress(name));
            Console.WriteLine($"GL {gl.GetStringS(StringName.Renderer)} version={gl.GetStringS(StringName.Version)}");
        }
        catch { SDL_GL_DestroyContext(context); plan?.Log.Remove("context"); throw; }
    }

    private readonly int owner = Environment.CurrentManagedThreadId;

    private void Current()
    {
        if (Environment.CurrentManagedThreadId != owner) throw new InvalidOperationException("GL owner thread");
        if (SDL_GL_GetCurrentContext() == context && SDL_GL_GetCurrentWindow() == window) return;
        if (SDL_GL_MakeCurrent(window, context) && SDL_GL_GetCurrentContext() == context && SDL_GL_GetCurrentWindow() == window) return;
        lost = true;
        context2D?.AbandonContext(false);
        throw new Kne.GraphicsPrototype.Adapter.OutputFault("make current", SDL_GetError() ?? "GL context");
    }

    public void Show(bool red) => Clear(red, .25f);

    internal void Clear(bool red, float green)
    {
        Current();
        gl.Viewport(0, 0, (uint)width, (uint)height);
        gl.ClearColor(red ? 1f : 0f, green, red ? 0f : 1f, 1f);
        gl.Clear(ClearBufferMask.ColorBufferBit);
        if (sample)
        {
            byte* pixel = stackalloc byte[4];
            gl.ReadPixels(0, 0, 1, 1, Silk.NET.OpenGL.PixelFormat.Rgba, PixelType.UnsignedByte, pixel);
            Console.WriteLine($"before-present RGB={pixel[0]},{pixel[1]},{pixel[2]}");
            sample = false;
        }
        if (gl.GetError() != GLEnum.NoError) throw new InvalidOperationException("GL clear");
        Program.Require(SDL_GL_SwapWindow(window), "swap GL");
    }

    public void TestSkia()
    {
        Current();
        SkiaProbe.Gl(width, height);
        Program.Require(SDL_GL_SwapWindow(window), "swap Skia");
    }

    public void Dispose()
    {
        if (Environment.CurrentManagedThreadId != owner) throw new InvalidOperationException("GL owner thread");
        try
        {
            if (!lost) Current();
            ReleaseScene();
        }
        finally
        {
            gl.Dispose();
            Program.Require(SDL_GL_DestroyContext(context), "delete GL");
            plan?.Log.Remove("context");
        }
    }
}

// Use the existing SDL3 HWND or context directly. Veldrid.StartupUtilities
// would create its own SDL2 window and invalidate the comparison.
internal unsafe sealed class VeldridOutput : IOutput
{
    private readonly GraphicsDevice device;
    private readonly int width, height;
    private readonly SDL_Window* window;
    private SDL_GLContextState* context;

    internal VeldridOutput(SDL_Window* window, nint hwnd, bool vulkan, uint width, uint height)
    {
        this.window = window;
        this.width = (int)width;
        this.height = (int)height;
        var options = new GraphicsDeviceOptions(false, null, true);
        if (vulkan)
        {
            nint module = SDL_GetPointerProperty(SDL_GetWindowProperties(window), SDL_PROP_WINDOW_WIN32_INSTANCE_POINTER, 0);
            Program.Require(module != 0, "Win32 instance");
            device = GraphicsDevice.CreateVulkan(options, new SwapchainDescription(
                SwapchainSource.CreateWin32(hwnd, module), width, height, null, true));
        }
        else
        {
            context = SDL_GL_CreateContext(window);
            Program.Require(context != null, "Veldrid GL");
            try
            {
                var platform = new OpenGLPlatformInfo((nint)context,
                    name => SDL_GL_GetProcAddress(name),
                    c => Program.Require(SDL_GL_MakeCurrent(this.window, (SDL_GLContextState*)c), "make current"),
                    () => (nint)SDL_GL_GetCurrentContext(),
                    () => Program.Require(SDL_GL_MakeCurrent(this.window, null), "release current"),
                    _ => Destroy(),
                    () => Program.Require(SDL_GL_SwapWindow(this.window), "swap"),
                    sync => Program.Require(SDL_GL_SetSwapInterval(sync ? 1 : 0), "swap interval"));
                device = GraphicsDevice.CreateOpenGL(options, platform, width, height);
            }
            catch { Destroy(); throw; }
        }
        Console.WriteLine($"Veldrid {device.BackendType} {device.DeviceName} version={device.ApiVersion}");
    }

    private void Destroy()
    {
        if (context == null) return;
        Program.Require(SDL_GL_DestroyContext(context), "destroy Veldrid GL");
        context = null;
    }

    public void Show(bool red)
    {
        using var list = device.ResourceFactory.CreateCommandList();
        list.Begin();
        list.SetFramebuffer(device.SwapchainFramebuffer);
        list.ClearColorTarget(0, new RgbaFloat(red ? 1 : 0, .25f, red ? 0 : 1, 1));
        list.End();
        device.SubmitCommands(list);
        device.SwapBuffers();
        device.WaitForIdle();
    }

    public void TestSkia()
    {
        if (device.BackendType == GraphicsBackend.OpenGL)
        {
            var info = device.GetOpenGLInfo();
            Exception? error = null;
            // Veldrid owns this context on its GL thread. The SDL event loop
            // stays on the main thread, including during the bridge test.
            info.ExecuteOnGLThread(() =>
            {
                try { SkiaProbe.Gl(width, height); }
                catch (Exception ex) { error = ex; }
            });
            info.FlushAndFinish();
            if (error != null) throw new InvalidOperationException("Veldrid GL bridge", error);
            device.SwapBuffers();
            return;
        }
        var vk = device.GetVulkanInfo();
        using var api = Silk.NET.Vulkan.Vk.GetApi();
        using var texture = device.ResourceFactory.CreateTexture(TextureDescription.Texture2D(64, 64, 1, 1,
            Veldrid.PixelFormat.B8_G8_R8_A8_UNorm, TextureUsage.RenderTarget | TextureUsage.Sampled));
        if (vk.GetVkImage(texture) == 0) throw new InvalidOperationException("Missing Veldrid image");
        Console.WriteLine($"Veldrid VkImage=ok queue={vk.GraphicsQueueFamilyIndex} attachments={device.SwapchainFramebuffer.ColorTargets.Count}");
        SkiaProbe.Vulkan(api, vk.Instance, vk.PhysicalDevice, vk.Device, vk.GraphicsQueue, vk.GraphicsQueueFamilyIndex);
    }

    public void Dispose()
    {
        device.Dispose();
        Destroy();
    }
}
