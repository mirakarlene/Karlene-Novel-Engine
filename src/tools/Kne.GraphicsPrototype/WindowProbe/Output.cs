// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using SDL;
using static SDL.SDL3;
using Veldrid;
using Veldrid.OpenGL;

namespace Kne.GraphicsPrototype.WindowProbe;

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
                try { GlProbe.Gl(width, height, name => SDL_GL_GetProcAddress(name)); }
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
        VulkanProbe.Vulkan(api, vk.Instance, vk.PhysicalDevice, vk.Device, vk.GraphicsQueue, vk.GraphicsQueueFamilyIndex);
    }

    public void Dispose()
    {
        device.Dispose();
        Destroy();
    }
}
