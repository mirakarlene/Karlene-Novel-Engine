// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using SDL;
using Silk.NET.Vulkan;
using SkiaSharp;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe class SkiaProbe
{
    internal static void Gl(int width, int height)
    {
        using var functions = GRGlInterface.CreateOpenGl(name => SDL3.SDL_GL_GetProcAddress(name));
        using var context = GRContext.CreateGl(functions) ?? throw new NotSupportedException("Skia GL context");
        using var target = new GRBackendRenderTarget(width, height, 0, 8, new GRGlFramebufferInfo(0, 0x8058)); // GL_RGBA8
        using var surface = SKSurface.Create(context, target, GRSurfaceOrigin.BottomLeft, SKColorType.Rgba8888);
        Draw(context, surface);
    }

    private static void Draw(GRContext context, SKSurface? surface)
    {
        if (surface?.Context == null) throw new NotSupportedException("No GPU surface");
        surface.Canvas.Clear(SKColors.Teal);
        surface.Flush();
        context.Submit(true);
        Console.WriteLine($"native={SkiaSharpVersion.Native} Skia={context.Backend} GPU surface=ok thread={Environment.CurrentManagedThreadId}");
    }
}
