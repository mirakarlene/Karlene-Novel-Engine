// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using Veldrid;
using Veldrid.Sdl2;
using Veldrid.SPIRV;
using Veldrid.StartupUtilities;

namespace KNE;

internal sealed record GraphicsTexture(long Id, int Width, int Height, byte[] Pixels)
{
    internal long Revision { get; init; }
}
internal sealed record GraphicsSprite(GraphicsTexture Texture, Rect Bounds, float Opacity = 1);
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GraphicsVertex(Vector2 Position, Vector2 Uv, Vector4 Color);
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GraphicsShaderGlobals(Vector4 Frame, Vector4 Origin);
internal sealed record GraphicsFrame(int Width, int Height, IReadOnlyList<GraphicsSprite> Sprites, IReadOnlyList<GraphicsVertex>? Geometry = null)
{
    internal RgbaFloat ClearColor { get; init; }
}
internal sealed class GraphicsPixels(int width, int height, byte[] pixels, string backend, int draws, long bytes, double milliseconds, int samples, Action<byte[]>? release = null) : IDisposable
{
    internal int Width { get; } = width;
    internal int Height { get; } = height;
    private byte[] data = pixels;
    internal byte[] Pixels => data;
    internal string Backend { get; } = backend;
    internal int DrawCalls { get; } = draws;
    internal long TrackedGpuBytes { get; } = bytes;
    internal double Milliseconds { get; } = milliseconds;
    internal int MsaaSamples { get; } = samples;
    internal bool SharedOutput { get; init; }
    internal string? Warning { get; set; }
    public void Dispose()
    {
        byte[] buffer = Interlocked.Exchange(ref data, Array.Empty<byte>());
        if (buffer.Length > 0) release?.Invoke(buffer);
    }
}

/// <summary>Native offscreen compositor. All creation, rendering and disposal belong to its worker thread.</summary>
internal sealed class NativeGraphicsRenderer : IDisposable
{
    private sealed class CachedTexture(Texture texture, ResourceSet binding, long bytes, long revision)
    {
        internal Texture Texture { get; } = texture;
        internal ResourceSet Binding { get; } = binding;
        internal long Bytes { get; } = bytes;
        internal long Revision { get; set; } = revision;
        internal long LastFrame { get; set; }
    }

    private readonly GraphicsDevice device;
    private readonly Sdl2Window? window;
    private readonly ResourceLayout layout;
    private readonly Dictionary<string, Shader[]> shaderVariants = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Pipeline> pipelines = new(StringComparer.Ordinal);
    private string fragmentSource = FragmentShader;
    private readonly DeviceBuffer shaderGlobals;
    private readonly CommandList commands;
    private Fence? readbackFence;
    private readonly DeviceBuffer vertexBuffer;
    private readonly Dictionary<long, CachedTexture> textures = [];
    private readonly HashSet<long> frameTextures = [];
    private readonly GraphicsTexture white = new(long.MinValue, 1, 1, [255, 255, 255, 255]);
    private Texture? target, resolved, staging;
    private Framebuffer? framebuffer;
    private Pipeline? pipeline;
    private Texture? scratch;
    private Framebuffer? scratchFramebuffer;
    private ResourceSet? resolvedBinding, scratchBinding;
    private DeviceBuffer? passVertices;
    private int width, height, samples = -1;
    private volatile bool disposed;
    private volatile bool acceptReadbacks;
    private byte[]? readbackBuffer;
    private long textureBytes;
    private long frameNumber;
    private long lastReadbackAt;
    private long cacheBudget = 64 * 1024 * 1024;
    private static readonly object glCreation = new();
    internal string Backend => device.BackendType switch
    {
        GraphicsBackend.Direct3D11 => "directx",
        GraphicsBackend.Vulkan => "vulkan",
        _ => "opengl"
    };
    internal int SurfaceCreations { get; private set; }
    internal int PipelineCreations { get; private set; }
    internal int ShaderVariantCount => shaderVariants.Count;
    internal int Readbacks { get; private set; }
    internal int TextureCreations { get; private set; }
    internal int TextureUploads { get; private set; }
    internal int ReadbackAllocations { get; private set; }
    private const int MaximumVertices = 65536;

    internal static NativeGraphicsRenderer Create(string api, bool vsync)
    {
        // Guard before probing any driver. A native failure can take down the whole test host.
        if (GraphicsEnvironment.SoftwareOnly && (api is "auto" or "directx" or "vulkan" or "opengl"))
            throw new PlatformNotSupportedException("Native rendering requires the GPU test profile.");

        if (api == "auto")
        {
            var failures = new List<Exception>();
            foreach (string candidate in new[] { "opengl", "vulkan", "directx" })
            {
                try { return Create(candidate, vsync); }
                catch (Exception error) when (error is not OutOfMemoryException) { failures.Add(error); }
            }
            throw new AggregateException("OpenGL, Vulkan и DirectX недоступны.", failures);
        }
        var backend = api switch
        {
            "directx" => GraphicsBackend.Direct3D11,
            "vulkan" => GraphicsBackend.Vulkan,
            "opengl" => GraphicsBackend.OpenGL,
            _ => throw new ArgumentException("Неизвестный графический API.", nameof(api))
        };
        var options = new GraphicsDeviceOptions(false, null, vsync, ResourceBindingModel.Improved, true, true);
        GraphicsDevice? device = null; Sdl2Window? window = null;
        try
        {
            if (backend == GraphicsBackend.Direct3D11) device = GraphicsDevice.CreateD3D11(options);
            else if (backend == GraphicsBackend.Vulkan) device = GraphicsDevice.CreateVulkan(options);
            else lock (glCreation)
                lock (SilkLayerContext.CreationLock)
                    VeldridStartup.CreateWindowAndGraphicsDevice(new WindowCreateInfo(0, 0, 1, 1, Veldrid.WindowState.Hidden, "KNE · OpenGL context"), options, GraphicsBackend.OpenGL, out window, out device);
            if (device.BackendType != backend) throw new InvalidOperationException("Драйвер создал другой API вместо выбранного: " + api);
            return new(device, window);
        }
        catch (Exception error)
        {
            device?.Dispose();
            window?.Close();
            if (backend == GraphicsBackend.Direct3D11 && error is not OutOfMemoryException)
                throw new InvalidOperationException("DirectX (Direct3D 11) недоступен: " + error.Message, error);
            throw;
        }
    }

    private NativeGraphicsRenderer(GraphicsDevice device, Sdl2Window? window)
    {
        this.device = device; this.window = window;
        var factory = device.ResourceFactory;
        layout = factory.CreateResourceLayout(new ResourceLayoutDescription(
            new ResourceLayoutElementDescription("Image", ResourceKind.TextureReadOnly, ShaderStages.Fragment),
            new ResourceLayoutElementDescription("ImageSampler", ResourceKind.Sampler, ShaderStages.Fragment),
            new ResourceLayoutElementDescription("KneGlobals", ResourceKind.UniformBuffer, ShaderStages.Fragment)));
        shaderGlobals = factory.CreateBuffer(new BufferDescription(32, BufferUsage.UniformBuffer | BufferUsage.Dynamic));
        commands = factory.CreateCommandList();
        vertexBuffer = factory.CreateBuffer(new BufferDescription(MaximumVertices * 32u, BufferUsage.VertexBuffer | BufferUsage.Dynamic));
    }

    internal GraphicsPixels Render(GraphicsFrame frame, int msaaSamples, CompiledShaderGraph? shader = null, float seconds = 0, Vector2 screenOrigin = default, Vector2 screenSize = default) =>
        RenderCore(frame, msaaSamples, shader, seconds, screenOrigin, screenSize, null);

    internal GraphicsPixels RenderChain(GraphicsFrame frame, IReadOnlyList<CompiledShaderGraph> programs, float seconds = 0,
        Vector2 screenOrigin = default, Vector2 screenSize = default, DirectXShaderOutput? output = null)
    {
        if (programs.Count is < 1 or > 16 || frame.Sprites.Count != 1 || frame.Sprites[0].Bounds != new Rect(0, 0, frame.Width, frame.Height) || frame.Geometry?.Count > 0)
            throw new ArgumentException("Цепочка шейдеров требует одну полноэкранную текстуру и от 1 до 16 проходов.");
        // Fullscreen fragments cover the same pixels at every MSAA level; multisampling buys no edge quality here.
        return RenderCore(frame, 0, programs[0], seconds, screenOrigin, screenSize, programs, output);
    }

    internal GraphicsPixels RenderCompositeChain(GraphicsFrame frame, IReadOnlyList<CompiledShaderGraph> programs,
        float seconds, Vector2 screenOrigin, Vector2 screenSize, DirectXShaderOutput? output = null)
    {
        if (programs.Count is < 1 or > 16) throw new ArgumentException("Нужно от 1 до 16 проходов шейдера.");
        // Draw the cached background layers into a sampled render target before the
        // first effect. Only the final result crosses back to WPF.
        return RenderCore(frame, 0, null, seconds, screenOrigin, screenSize, programs, output);
    }

    private GraphicsPixels RenderCore(GraphicsFrame frame, int msaaSamples, CompiledShaderGraph? shader, float seconds,
        Vector2 screenOrigin, Vector2 screenSize, IReadOnlyList<CompiledShaderGraph>? passes, DirectXShaderOutput? output = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        acceptReadbacks = true;
        Validate(frame, msaaSamples);
        if (!float.IsFinite(seconds) || !float.IsFinite(screenOrigin.X) || !float.IsFinite(screenOrigin.Y) || !float.IsFinite(screenSize.X) || !float.IsFinite(screenSize.Y)) throw new ArgumentException("Некорректные часы или координаты шейдера.");
        SelectShader(shader?.Glsl ?? FragmentShader);
        // Upload the complete constant buffer in one call, including both its aligned vectors.
        device.UpdateBuffer(shaderGlobals, 0, new GraphicsShaderGlobals(
            new Vector4(seconds, frame.Width, frame.Height, 0),
            new Vector4(screenOrigin.X, screenOrigin.Y, screenSize.X == 0 ? frame.Width : screenSize.X, screenSize.Y == 0 ? frame.Height : screenSize.Y)));
        var watch = Stopwatch.StartNew();
        EnsureSurface(frame.Width, frame.Height, msaaSamples);
        var directX = output != null && device.GetD3D11Info(out var info) ? info : null;
        if (directX == null) EnsureStaging();
        Pipeline[] passPipelines = [];
        int firstEffect = shader == null ? 0 : 1;
        if (passes != null && passes.Count > firstEffect)
        {
            EnsurePassSurface();
            var firstPipeline = pipeline;
            passPipelines = new Pipeline[passes.Count - firstEffect];
            for (int i = 0; i < passPipelines.Length; i++)
            { SelectShader(passes[firstEffect + i].Glsl); EnsurePipeline(); passPipelines[i] = pipeline!; }
            pipeline = firstPipeline;
        }
        frameNumber++;
        if (passes == null && frame.Sprites.Count == 1 && frame.Geometry is not { Count: > 0 } &&
            textures.Count == 1 && !textures.ContainsKey(frame.Sprites[0].Texture.Id))
        {
            var source = frame.Sprites[0].Texture;
            var previous = textures.Values.First();
            if (previous.Texture.Width == source.Width && previous.Texture.Height == source.Height && previous.Bytes <= cacheBudget)
            {
                UploadTexture(previous.Texture, source, previous.Bytes);
                previous.Revision = source.Revision;
                textures.Clear(); textures.Add(source.Id, previous);
            }
        }
        bool retiredTextures = TrimTextures(frame, retainUnused: passes != null);
        // Prepare resources before command recording, so rejected uploads cannot leave an open command list.
        foreach (var sprite in frame.Sprites) _ = TextureBinding(sprite.Texture);
        if (frame.Geometry is { Count: > 0 }) _ = TextureBinding(white);
        int geometryCount = frame.Geometry?.Count ?? 0, vertexCount = frame.Sprites.Count * 6 + geometryCount;
        var vertices = ArrayPool<GraphicsVertex>.Shared.Rent(Math.Max(1, vertexCount));
        byte[]? pixels = null;
        try
        {
            int index = 0;
            foreach (var sprite in frame.Sprites)
            {
                float left = (float)sprite.Bounds.Left, right = (float)sprite.Bounds.Right, top = (float)sprite.Bounds.Top, bottom = (float)sprite.Bounds.Bottom;
                var color = new Vector4(sprite.Opacity);
                vertices[index++] = Vertex(left, top, 0, 0, color); vertices[index++] = Vertex(right, top, 1, 0, color); vertices[index++] = Vertex(left, bottom, 0, 1, color);
                vertices[index++] = Vertex(right, top, 1, 0, color); vertices[index++] = Vertex(right, bottom, 1, 1, color); vertices[index++] = Vertex(left, bottom, 0, 1, color);
            }
            if (frame.Geometry != null)
                foreach (var vertex in frame.Geometry) vertices[index++] = Vertex(vertex.Position.X, vertex.Position.Y, vertex.Uv.X, vertex.Uv.Y, vertex.Color);
            if (vertexCount > 0) device.UpdateBuffer(vertexBuffer, 0, vertices.AsSpan(0, vertexCount));
            commands.Begin();
            commands.PushDebugGroup(shader != null ? "KNE post-effect pass" :
                passes != null ? "KNE cached layer composition" : "KNE layer preparation");
            commands.SetFramebuffer(framebuffer);
            commands.ClearColorTarget(0, frame.ClearColor);
            commands.SetFullViewports(); commands.SetPipeline(pipeline); commands.SetVertexBuffer(0, vertexBuffer);
            int draws = 0;
            foreach (var sprite in frame.Sprites)
            {
                commands.SetGraphicsResourceSet(0, TextureBinding(sprite.Texture));
                commands.Draw(6, 1, (uint)(draws * 6), 0); draws++;
            }
            if (geometryCount > 0)
            {
                commands.SetGraphicsResourceSet(0, TextureBinding(white)); commands.Draw((uint)geometryCount, 1, (uint)(frame.Sprites.Count * 6), 0); draws++;
            }
            if (msaaSamples > 0) commands.ResolveTexture(target, resolved);
            commands.PopDebugGroup();
            Texture final = resolved!;
            for (int i = 0; i < passPipelines.Length; i++)
            {
                commands.PushDebugGroup("KNE post-effect pass");
                bool toScratch = (i & 1) == 0;
                commands.SetFramebuffer(toScratch ? scratchFramebuffer! : framebuffer!);
                commands.ClearColorTarget(0, new RgbaFloat(0, 0, 0, 0)); commands.SetFullViewports();
                commands.SetPipeline(passPipelines[i]); commands.SetVertexBuffer(0, passVertices!);
                commands.SetGraphicsResourceSet(0, toScratch ? resolvedBinding! : scratchBinding!);
                commands.Draw(6); draws++; final = toScratch ? scratch! : resolved!;
                commands.PopDebugGroup();
            }
            if (directX != null)
            {
                commands.End();
                device.SubmitCommands(commands);
                bool copied;
                using (RuntimeProfile.Measure("gpu.d3dimage.copy", Backend, (long)width * height * 4))
                    copied = output!.TryCopy(directX, final);
                if (copied)
                {
                    if (staging != null && Stopwatch.GetElapsedTime(lastReadbackAt).TotalMilliseconds >= 500)
                    {
                        // Keep the fallback buffers warm during a brief transition.
                        // Stable GPU output needs neither the staging texture nor the CPU array.
                        staging.Dispose(); staging = null;
                        Interlocked.Exchange(ref readbackBuffer, null);
                    }
                    TrimShaderVariants();
                    return new GraphicsPixels(width, height, [], Backend, draws, FrameBytes(shared: true),
                        watch.Elapsed.TotalMilliseconds, msaaSamples) { SharedOutput = true };
                }
                // If sharing fails, read the already rendered frame into the existing bitmap path.
                EnsureStaging();
                commands.Begin();
            }
            commands.PushDebugGroup("KNE output readback");
            commands.CopyTexture(final, staging!);
            commands.PopDebugGroup();
            commands.End();
            lastReadbackAt = Stopwatch.GetTimestamp();
            using var readbackTiming = RuntimeProfile.Measure("gpu.readback", Backend, (long)width * height * 4);
            // Vulkan maps host memory without waiting for its producer. Direct3D 11
            // maps the staging resource synchronously, and OpenGL maps it on the command queue.
            if (device.BackendType == GraphicsBackend.Vulkan)
            {
                readbackFence ??= device.ResourceFactory.CreateFence(false);
                device.SubmitCommands(commands, readbackFence);
                device.WaitForFence(readbackFence);
                device.ResetFence(readbackFence);
            }
            else device.SubmitCommands(commands);
            Readbacks++;
            var mapped = device.Map(staging!, MapMode.Read);
            pixels = Interlocked.Exchange(ref readbackBuffer, null);
            int byteCount = checked(width * height * 4);
            if (pixels?.Length != byteCount) { pixels = GC.AllocateUninitializedArray<byte>(byteCount); ReadbackAllocations++; }
            try
            {
                int stride = width * 4;
                if (device.IsUvOriginTopLeft && mapped.RowPitch == stride)
                    Marshal.Copy(mapped.Data, pixels, 0, byteCount);
                else for (int row = 0; row < height; row++)
                {
                    int sourceRow = device.IsUvOriginTopLeft ? row : height - row - 1;
                    Marshal.Copy(mapped.Data + checked(sourceRow * (int)mapped.RowPitch), pixels, row * stride, stride);
                }
            }
            finally { device.Unmap(staging!); }
            bool retiredShaders = TrimShaderVariants();
            if (device.BackendType == GraphicsBackend.OpenGL && (retiredTextures || retiredShaders))
                device.WaitForIdle(); // Drain Veldrid's deferred GL deletes only when resources retire.
            long allocated = FrameBytes(shared: false);
            watch.Stop();
            var result = new GraphicsPixels(width, height, pixels, Backend, draws, allocated, watch.Elapsed.TotalMilliseconds, msaaSamples, ReturnReadback);
            pixels = null; return result;
        }
        finally { if (pixels != null) ReturnReadback(pixels); ArrayPool<GraphicsVertex>.Shared.Return(vertices); }

        long FrameBytes(bool shared) => textureBytes + (long)width * height * 4 *
            ((msaaSamples > 0 ? msaaSamples + 1 : 1) + (staging == null ? 0 : 1) + (scratch == null ? 0 : 1) + (shared ? 1 : 0));
    }

    private void ReturnReadback(byte[] buffer)
    {
        if (!disposed && acceptReadbacks && buffer.Length <= Volatile.Read(ref cacheBudget))
        {
            Interlocked.CompareExchange(ref readbackBuffer, buffer, null);
            if (disposed || !acceptReadbacks) Interlocked.Exchange(ref readbackBuffer, null);
        }
    }

    private GraphicsVertex Vertex(float x, float y, float u, float v, Vector4 color)
    {
        float py = 1 - y * 2 / height;
        if (device.IsClipSpaceYInverted) py = -py;
        return new(new(x * 2 / width - 1, py), new(u, v), color);
    }
    private bool TrimTextures(GraphicsFrame frame, bool retainUnused)
    {
        frameTextures.Clear();
        long missingBytes = 0;
        int missingCount = 0;
        foreach (var sprite in frame.Sprites) CountTexture(sprite.Texture);
        if (frame.Geometry is { Count: > 0 }) CountTexture(white);

        // The shader presenter alternates targets on one device. Retain their
        // uploads until the existing VRAM budget needs space for the current pass.
        if (retainUnused && FitsBudget()) return false;
        var candidates = textures.Where(pair => !frameTextures.Contains(pair.Key));
        if (retainUnused) candidates = candidates.OrderBy(pair => pair.Value.LastFrame);
        bool removed = false;
        foreach (var (key, entry) in candidates.ToArray())
        {
            entry.Binding.Dispose();
            entry.Texture.Dispose();
            textures.Remove(key);
            textureBytes -= entry.Bytes;
            removed = true;
            if (retainUnused && FitsBudget()) break;
        }
        return removed;

        bool FitsBudget() => textureBytes + missingBytes <= cacheBudget && textures.Count + missingCount <= 256;
        void CountTexture(GraphicsTexture source)
        {
            if (!frameTextures.Add(source.Id) || textures.ContainsKey(source.Id)) return;
            missingBytes += (long)source.Width * source.Height * 4;
            missingCount++;
        }
    }

    private void UploadTexture(Texture texture, GraphicsTexture source, long bytes)
    {
        using var timing = RuntimeProfile.Measure("gpu.texture.upload", Backend, bytes);
        device.UpdateTexture(texture, source.Pixels, 0, 0, 0, (uint)source.Width, (uint)source.Height, 1, 0, 0);
        TextureUploads++;
    }

    private ResourceSet TextureBinding(GraphicsTexture source)
    {
        if (textures.TryGetValue(source.Id, out var existing))
        {
            if (existing.Revision != source.Revision)
            {
                UploadTexture(existing.Texture, source, existing.Bytes);
                existing.Revision = source.Revision;
            }
            existing.LastFrame = frameNumber;
            return existing.Binding;
        }
        long bytes = (long)source.Width * source.Height * 4;
        if (textures.Count >= 256 || textureBytes + bytes > cacheBudget)
            throw new InvalidOperationException("Подготовка графики превышает лимит кэша ресурсов.");
        using var timing = RuntimeProfile.Measure("gpu.texture.create", Backend, bytes);
        var texture = device.ResourceFactory.CreateTexture(TextureDescription.Texture2D((uint)source.Width, (uint)source.Height, 1, 1, PixelFormat.B8_G8_R8_A8_UNorm, TextureUsage.Sampled));
        TextureCreations++;
        try
        {
            UploadTexture(texture, source, bytes);
            var binding = device.ResourceFactory.CreateResourceSet(new ResourceSetDescription(layout, texture, device.LinearSampler, shaderGlobals));
            textureBytes += bytes;
            textures.Add(source.Id, new(texture, binding, bytes, source.Revision) { LastFrame = frameNumber });
            return binding;
        }
        catch { texture.Dispose(); throw; }
    }
    private void EnsureSurface(int nextWidth, int nextHeight, int nextSamples)
    {
        if (width == nextWidth && height == nextHeight && samples == nextSamples && framebuffer != null) { EnsurePipeline(); return; }
        device.WaitForIdle(); DisposeSurface(); width = nextWidth; height = nextHeight; samples = nextSamples;
        SurfaceCreations++;
        var count = nextSamples switch { 2 => TextureSampleCount.Count2, 4 => TextureSampleCount.Count4, _ => TextureSampleCount.Count1 };
        if (count > device.GetSampleCountLimit(PixelFormat.B8_G8_R8_A8_UNorm, false)) throw new NotSupportedException("Запрошенный MSAA не поддерживается устройством.");
        var factory = device.ResourceFactory;
        target = factory.CreateTexture(TextureDescription.Texture2D((uint)width, (uint)height, 1, 1, PixelFormat.B8_G8_R8_A8_UNorm, TextureUsage.RenderTarget | (samples == 0 ? TextureUsage.Sampled : 0), count));
        resolved = samples == 0 ? target : factory.CreateTexture(TextureDescription.Texture2D((uint)width, (uint)height, 1, 1, PixelFormat.B8_G8_R8_A8_UNorm, TextureUsage.RenderTarget));
        framebuffer = factory.CreateFramebuffer(new FramebufferDescription(null, target));
        EnsurePipeline();
    }
    private void EnsureStaging() => staging ??= device.ResourceFactory.CreateTexture(TextureDescription.Texture2D(
        (uint)width, (uint)height, 1, 1, PixelFormat.B8_G8_R8_A8_UNorm, TextureUsage.Staging));
    private void SelectShader(string fragment)
    {
        // A chain with a captured input starts at the effect. The base shader
        // is only needed when drawing an unfiltered layer or composing inputs.
        if (!shaderVariants.ContainsKey(fragment))
        {
            using var timing = RuntimeProfile.Measure("gpu.shader.compile", fragment == FragmentShader ? "base" : "effect");
            var compiled = device.ResourceFactory.CreateFromSpirv(new ShaderDescription(ShaderStages.Vertex, Encoding.UTF8.GetBytes(VertexShader), "main"), new ShaderDescription(ShaderStages.Fragment, Encoding.UTF8.GetBytes(fragment), "main"));
            shaderVariants.Add(fragment, compiled);
        }
        fragmentSource = fragment;
        pipeline = pipelines.GetValueOrDefault(fragment);
    }
    private bool TrimShaderVariants()
    {
        // Keep every pipeline referenced by the submission alive until its output is ready.
        bool retired = shaderVariants.Count > 17;
        while (shaderVariants.Count > 17)
        {
            string oldest = shaderVariants.Keys.First(key => key != fragmentSource);
            if (pipelines.Remove(oldest, out var oldPipeline)) oldPipeline.Dispose();
            foreach (var old in shaderVariants[oldest]) old.Dispose(); shaderVariants.Remove(oldest);
        }
        return retired;
    }
    private void EnsurePipeline()
    {
        if (pipelines.TryGetValue(fragmentSource, out var cached)) { pipeline = cached; return; }
        var factory = device.ResourceFactory;
        var blend = new BlendStateDescription(new RgbaFloat(0, 0, 0, 0), new BlendAttachmentDescription(true, BlendFactor.One, BlendFactor.InverseSourceAlpha, BlendFunction.Add, BlendFactor.One, BlendFactor.InverseSourceAlpha, BlendFunction.Add));
        pipeline = factory.CreateGraphicsPipeline(new GraphicsPipelineDescription(blend, DepthStencilStateDescription.Disabled,
            new RasterizerStateDescription(FaceCullMode.None, PolygonFillMode.Solid, FrontFace.Clockwise, false, false), PrimitiveTopology.TriangleList,
            new ShaderSetDescription([new VertexLayoutDescription(new VertexElementDescription("Position", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float2),
                new VertexElementDescription("Uv", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float2), new VertexElementDescription("Color", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float4))], shaderVariants[fragmentSource]), [layout], framebuffer!.OutputDescription));
        pipelines.Add(fragmentSource, pipeline); PipelineCreations++;
    }
    private void EnsurePassSurface()
    {
        if (scratch != null) return;
        var factory = device.ResourceFactory;
        scratch = factory.CreateTexture(TextureDescription.Texture2D((uint)width, (uint)height, 1, 1, PixelFormat.B8_G8_R8_A8_UNorm, TextureUsage.RenderTarget | TextureUsage.Sampled));
        scratchFramebuffer = factory.CreateFramebuffer(new FramebufferDescription(null, scratch));
        resolvedBinding = factory.CreateResourceSet(new ResourceSetDescription(layout, resolved!, device.LinearSampler, shaderGlobals));
        scratchBinding = factory.CreateResourceSet(new ResourceSetDescription(layout, scratch, device.LinearSampler, shaderGlobals));
        passVertices = factory.CreateBuffer(new BufferDescription(6 * 32, BufferUsage.VertexBuffer));
        float top = device.IsUvOriginTopLeft ? 0 : 1, bottom = 1 - top;
        GraphicsVertex[] vertices = [Vertex(0, 0, 0, top, Vector4.One), Vertex(width, 0, 1, top, Vector4.One), Vertex(0, height, 0, bottom, Vector4.One),
            Vertex(width, 0, 1, top, Vector4.One), Vertex(width, height, 1, bottom, Vector4.One), Vertex(0, height, 0, bottom, Vector4.One)];
        device.UpdateBuffer(passVertices, 0, vertices);
    }
    internal static void Validate(GraphicsFrame frame, int samples)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (frame.Width < 1 || frame.Height < 1 || frame.Width > 8192 || frame.Height > 8192 || (long)frame.Width * frame.Height > 16 * 1024 * 1024 || samples is not (0 or 2 or 4)) throw new ArgumentOutOfRangeException(nameof(frame));
        if (frame.Sprites == null || frame.Sprites.Count > 500 || (frame.Geometry?.Count ?? 0) % 3 != 0 || frame.Sprites.Count * 6 + (frame.Geometry?.Count ?? 0) > MaximumVertices) throw new ArgumentException("Слишком большой или некорректный кадр.");
        foreach (var sprite in frame.Sprites)
            if (sprite.Texture == null || sprite.Texture.Width < 1 || sprite.Texture.Height < 1 || sprite.Texture.Width > 8192 || sprite.Texture.Height > 8192 || sprite.Texture.Pixels == null || (long)sprite.Texture.Width * sprite.Texture.Height * 4 > sprite.Texture.Pixels.Length ||
                sprite.Bounds.IsEmpty || !double.IsFinite(sprite.Bounds.X) || !double.IsFinite(sprite.Bounds.Y) || !double.IsFinite(sprite.Bounds.Width) || !double.IsFinite(sprite.Bounds.Height) || !float.IsFinite(sprite.Opacity) || sprite.Opacity < 0 || sprite.Opacity > 1)
                throw new ArgumentException("Некорректная текстура или координаты кадра.");
        if (frame.Geometry != null)
            foreach (var vertex in frame.Geometry)
                if (!float.IsFinite(vertex.Position.X) || !float.IsFinite(vertex.Position.Y) || !float.IsFinite(vertex.Uv.X) || !float.IsFinite(vertex.Uv.Y) || !float.IsFinite(vertex.Color.X) || !float.IsFinite(vertex.Color.Y) || !float.IsFinite(vertex.Color.Z) || !float.IsFinite(vertex.Color.W)) throw new ArgumentException("Некорректная геометрия кадра.");
    }
    private void DisposeSurface()
    {
        foreach (var cached in pipelines.Values) cached.Dispose(); pipelines.Clear();
        resolvedBinding?.Dispose(); scratchBinding?.Dispose(); scratchFramebuffer?.Dispose(); scratch?.Dispose(); passVertices?.Dispose();
        resolvedBinding = scratchBinding = null; scratchFramebuffer = null; scratch = null; passVertices = null;
        framebuffer?.Dispose(); staging?.Dispose(); if (resolved != target) resolved?.Dispose(); target?.Dispose(); pipeline = null; framebuffer = null; staging = resolved = target = null;
    }
    internal void SetCacheBudget(long bytes)
    {
        if (bytes <= 0) throw new ArgumentOutOfRangeException(nameof(bytes));
        if (bytes < cacheBudget && (framebuffer != null || textures.Count != 0)) ReleasePreparationResources();
        cacheBudget = bytes;
    }
    internal void ReleaseIdleSurface()
    {
        acceptReadbacks = false; Interlocked.Exchange(ref readbackBuffer, null);
        if (framebuffer != null)
        {
            device.WaitForIdle();
            DisposeSurface();
            if (device.BackendType == GraphicsBackend.OpenGL)
                device.WaitForIdle(); // Drain deferred GL deletion even if no new frame arrives.
        }
    }
    internal void ReleasePreparationResources()
    {
        ReleaseIdleSurface();
        foreach (var item in textures.Values) { item.Binding.Dispose(); item.Texture.Dispose(); }
        textures.Clear(); textureBytes = 0;
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        Interlocked.Exchange(ref readbackBuffer, null);
        try { device.WaitForIdle(); DisposeSurface(); foreach (var item in textures.Values) { item.Binding.Dispose(); item.Texture.Dispose(); } foreach (var variant in shaderVariants.Values) foreach (var shader in variant) shader.Dispose(); shaderVariants.Clear(); vertexBuffer.Dispose(); shaderGlobals.Dispose(); readbackFence?.Dispose(); commands.Dispose(); layout.Dispose(); }
        finally { device.Dispose(); window?.Close(); }
    }
    internal const string VertexShader = """
        #version 450
        layout(location=0) in vec2 Position;
        layout(location=1) in vec2 Uv;
        layout(location=2) in vec4 Color;
        layout(location=0) out vec2 fsUv;
        layout(location=1) out vec4 fsColor;
        void main(){ gl_Position=vec4(Position,0,1); fsUv=Uv; fsColor=Color; }
        """;
    private const string FragmentShader = """
        #version 450
        layout(set=0,binding=0) uniform texture2D Image;
        layout(set=0,binding=1) uniform sampler ImageSampler;
        layout(location=0) in vec2 fsUv;
        layout(location=1) in vec4 fsColor;
        layout(location=0) out vec4 outputColor;
        void main(){ outputColor=texture(sampler2D(Image,ImageSampler),fsUv)*fsColor; }
        """;
}
