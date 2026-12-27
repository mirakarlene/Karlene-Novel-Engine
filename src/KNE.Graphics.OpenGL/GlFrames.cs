// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using KNE.Graphics.Abstractions;
using Silk.NET.OpenGL;

namespace KNE.Graphics.OpenGL;

// Probe-only sink. The caller owns the destination and synchronizes its
// consumer. The scene FBO stays bound for reading until Copy returns.
internal interface IGlTarget
{
    void Copy(GL gl, int width, int height);
}

internal unsafe sealed partial class GlOutput : ISceneOutput
{
    // Resolve the complete set used by this path before uploading scene data.
    // In particular a working clear is not evidence that FBOs or sync work.
    private const string Required = """
        glGetString glGetIntegerv glGetError glViewport glEnable glDisable glClearColor glClear
        glBlendFunc glScissor glGenTextures glBindTexture glTexImage2D glTexParameteri glDeleteTextures
        glGenFramebuffers glBindFramebuffer glFramebufferTexture2D glCheckFramebufferStatus
        glBlitFramebuffer glDeleteFramebuffers glGenVertexArrays glBindVertexArray glDeleteVertexArrays
        glCreateShader glShaderSource glCompileShader glGetShaderiv glGetShaderInfoLog glDeleteShader
        glCreateProgram glAttachShader glLinkProgram glGetProgramiv glGetProgramInfoLog glUseProgram
        glDeleteProgram glGetUniformLocation glUniform1i glUniform2f glUniform4f glDrawArrays
        glFenceSync glClientWaitSync glDeleteSync glReadPixels
        """;

    private readonly record struct Resident(uint Id,uint Width,uint Height);
    private Dictionary<Asset, Resident> images = new();
    private readonly nint[] pending = new nint[2];
    private uint program, vao, framebuffer, target;
    private int bounds, fill, stroke, style, slot;
    internal Action<Draw, Projection>? TextCommand { get; init; }
    public Action<byte[]>? Capture { get; set; }
    public (long Wait, long Acquire, long Submit, long Present) LastTicks { get; private set; }

    private bool controls;

    public void Initialize(IReadOnlyDictionary<Asset, Pixels> assets, ShaderPair shaders)
    {
        controls = shaders.Controls;
        bool diagnostic = request.Readback, denyFence = DenyFence;
        Current();
        const string interop = " glColorMask glBlendEquation glActiveTexture glBindSampler glFinish";
        var functions = (Layer == null ? Required : Required + interop).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        foreach (var name in functions)
        {
            // Negative probe masks one symbol in this process only.
            if ((denyFence && name == "glFenceSync") || window.Resolve(name) == 0)
                throw new NotSupportedException($"GL missing function {name}");
        }
        int major = gl.GetInteger(GetPName.MajorVersion), minor = gl.GetInteger(GetPName.MinorVersion);
        int profile = gl.GetInteger(GetPName.ContextProfileMask);
        if (major < 3 || (major == 3 && minor < 3) || (profile & 1) == 0)
            throw new NotSupportedException($"GL needs desktop 3.3 core, got {major}.{minor} mask={profile}");
        string renderer = gl.GetStringS(StringName.Renderer);
        if (new[] { "llvmpipe", "softpipe", "GDI Generic", "SwiftShader", "Microsoft Basic Render" }
            .Any(name => renderer.Contains(name, StringComparison.OrdinalIgnoreCase)))
            throw new NotSupportedException("Software GL: " + renderer);

        KNE.Graphics.Backends.OutputLog.Write?.Invoke($"GL={major}.{minor} core profileMask={profile} vendor={gl.GetStringS(StringName.Vendor)} GLSL={gl.GetStringS(StringName.ShadingLanguageVersion)} functions={functions.Length} swapInterval={(request.VSync ? 1 : 0)}");
        if (gl.GetInteger(GetPName.MaxTextureSize) < Math.Max(width, height))
            throw new NotSupportedException("GL texture size limit");

        if (Timing != null) CreateTimers();
        if (request.DeferredProgram) deferred = shaders;
        else Compile(shaders);
        plan?.Step("assets");
        images = Resources.Replace(DeviceResources.Describe(assets), assets, Upload, default);
        Sample("upload");
        CreateTarget();
        Sample("targets");
        if (Layer != null && request.DeferredText == false) EnsureText();
        KNE.Graphics.Backends.OutputLog.Write?.Invoke($"fbo=RGBA8 complete uploads={images.Count} slots={pending.Length} readback={diagnostic}");
    }

    private ShaderPair? deferred;

    private void Compile(ShaderPair shaders)
    {
        program = gl.CreateProgram();
        Attach(ShaderType.VertexShader, shaders.Vertex);
        Attach(ShaderType.FragmentShader, shaders.Fragment);
        gl.LinkProgram(program);
        gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out int linked);
        if (linked == 0) throw new InvalidOperationException("GL link: " + gl.GetProgramInfoLog(program));
        gl.UseProgram(program);
        bounds = Location("p.bounds");
        fill = Location("p.fill");
        stroke = Location("p.stroke");
        style = Location("p.style");
        gl.Uniform2(Location("p.viewport"), (float)width, (float)height);
        gl.Uniform1(Location("source"), 0);
        vao = gl.GenVertexArray();
        gl.BindVertexArray(vao);

        Sample("pipelines");
    }

    public void Replace(IReadOnlyList<TextureRequest> requests, IReadOnlyDictionary<Asset, Pixels> decoded, CancellationToken token)
    {
        Drain();
        ClearImports();
        images = Resources.Replace(requests, decoded, Upload, token);
    }

    private DeviceResources.Entry<Resident> Upload(Pixels pixels)
    {
        fixed (byte* bytes = pixels.Rgba)
        {
            var entry = Texture(pixels.Width, pixels.Height, bytes);
            Timing?.Uploaded(pixels);
            if (Resources.Stats.Uploads == 0) Sample("texture-recorded");
            return new(new(entry.Value,pixels.Width,pixels.Height),entry.Bytes,entry.Dispose);
        }
    }

    private void CreateTarget()
    {
        plan?.Step("targets");
        // RGBA8 preserves the same SDR blend space and alpha as Vulkan even
        // when the default window framebuffer has no alpha channel.
        target = Resources.Rent(new((uint)width, (uint)height, (uint)InternalFormat.Rgba8, 0),
            () => Texture((uint)width, (uint)height, null));
        gl.BindTexture(TextureTarget.Texture2D, 0);
        framebuffer = gl.GenFramebuffer();
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
        gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, target, 0);
        var status = gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
        if (status != GLEnum.FramebufferComplete) throw new NotSupportedException($"GL RGBA8 FBO {status}");
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        gl.Disable(EnableCap.FramebufferSrgb);
        gl.Disable(EnableCap.Dither);
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
        gl.Viewport(0, 0, (uint)width, (uint)height);
        Check("setup");
    }

    private DeviceResources.Entry<uint> Texture(uint w, uint h, byte* bytes)
    {
        uint texture = gl.GenTexture();
        plan?.Log.Add("texture");
        gl.BindTexture(TextureTarget.Texture2D, texture);
        gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, w, h, 0, PixelFormat.Rgba, PixelType.UnsignedByte, bytes);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        void Release()
        {
            if (!lost) gl.DeleteTexture(texture);
            plan?.Log.Remove("texture");
        }
        try { Check("texture allocation"); }
        catch { Release(); throw; }
        return new(texture, checked((long)w * h * 4), Release);
    }

    private void Attach(ShaderType type, byte[] code)
    {
        using var reader = new StreamReader(new MemoryStream(code));
        if (reader.ReadLine() != "#version 450") throw new InvalidDataException(type.ToString());
        uint shader = gl.CreateShader(type);
        try
        {
            string source = "#version 330 core\n" + reader.ReadToEnd();
            gl.ShaderSource(shader, source);
            gl.CompileShader(shader);
            gl.GetShader(shader, ShaderParameterName.CompileStatus, out int compiled);
            if (compiled == 0) throw new InvalidOperationException($"{type}: {gl.GetShaderInfoLog(shader)}");
            gl.AttachShader(program, shader);
        }
        finally { gl.DeleteShader(shader); }
    }

    private int Location(string name)
    {
        int location = gl.GetUniformLocation(program, name);
        if (location < 0) throw new InvalidOperationException("GL uniform " + name);
        return location;
    }

    private void Check(string operation)
    {
        var error = gl.GetError();
        if ((uint)error == 0x0507) // GL_CONTEXT_LOST
        {
            lost = true;
            context2D?.AbandonContext(false);
        }
        if (error != GLEnum.NoError) throw new OutputFault(operation, $"GL {operation}: {error}");
    }

    public void Present(DrawingFrame frame)
    {
        Current();
        Resources.BeginFrame(frame);
        Resources.Validate(frame.Plan);
        if (deferred != null)
        {
            Compile(deferred);
            deferred = null;
        }
        float effect = ControlPass.Mode(frame, controls, out int end, Layer, false);
        bool overlay = end+1 < frame.Commands.Length;
        if (overlay && Layer == null) throw new NotSupportedException("Filtered UI needs Skia");
        if (overlay) EnsureFiltered();
        long begin = Stopwatch.GetTimestamp();
        // Limit outstanding GPU work to two frames. Swap flushes the fence
        // on this same context. No global glFinish in the render loop.
        if (pending[slot] != 0)
        {
            var result = gl.ClientWaitSync(pending[slot], 0u, 5_000_000_000);
            if (result != GLEnum.AlreadySignaled && result != GLEnum.ConditionSatisfied)
                throw new OutputFault("fence", $"GL frame fence {result}");
            gl.DeleteSync(pending[slot]);
            pending[slot] = 0;
        }
        if (Timing != null) ReadTimer(slot);
        long waited = Stopwatch.GetTimestamp();
        if (Timing != null) gl.QueryCounter(timers[2 * slot], QueryCounterTarget.Timestamp);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
        gl.ClearColor(0, 0, 0, 1);
        gl.Clear(ClearBufferMask.ColorBufferBit);
        gl.Enable(EnableCap.ScissorTest);
        int split = Layer?.Split(frame,end) ?? end;
        var input = ControlPass.Input(frame,effect,Timing);
        foreach (var draw in input.Commands.AsSpan(0, split))
        {
            if (!SceneQuad.Project(draw, input.Projection, (uint)width, (uint)height, TextCommand, out var q)) continue;
            // Rectangles are top-left based. GL scissor uses the bottom edge.
            gl.Scissor(q.X, height - q.Y - q.Height, (uint)q.Width, (uint)q.Height);
            if (q.Texture is { } texture) gl.BindTexture(TextureTarget.Texture2D, images[texture].Id);
            if (Timing != null) Timing.Trace.Parameters += 4 * 16;
            gl.Uniform4(bounds, q.Data.Bounds);
            gl.Uniform4(fill, q.Data.Fill);
            gl.Uniform4(stroke, q.Data.Stroke);
            gl.Uniform4(style, q.Data.Style);
            gl.DrawArrays(PrimitiveType.TriangleStrip, 0, 4);
        }
        gl.Disable(EnableCap.ScissorTest);
        if (split < end || frame.Transition != null) PaintLayer(input,split,end,0);
        if (plan is IGlTarget external)
        {
            if (effect != 0 || overlay || Timing != null || Capture != null)
                throw new NotSupportedException("Expected a complete SDR scene for the embedding probe.");
            external.Copy(gl, width, height);
            Check("external copy");
            return;
        }
        gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer,overlay ? filteredBuffer : 0);
        if (effect == 0)
            gl.BlitFramebuffer(0, 0, width, height, 0, 0, width, height, ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Nearest);
        else
        {
            // Replace the blit with the final scene filter. Never sample
            // from a texture attached to the active draw framebuffer.
            if (Timing != null) Timing.Trace.Parameters += 4 * 16;
            gl.BindTexture(TextureTarget.Texture2D, target);
            gl.Uniform4(bounds, 0f, 0f, (float)width, (float)height);
            gl.Uniform4(fill, (float)frame.Time.TotalSeconds, (float)(Timing?.RasterHeight ?? height), 0f, 0f);
            gl.Uniform4(stroke, ControlPass.Stage(frame));
            gl.Uniform4(style, 0f, 0f, effect, 1f);
            gl.DrawArrays(PrimitiveType.TriangleStrip, 0, 4);
            gl.BindTexture(TextureTarget.Texture2D, 0);
            if (overlay)
            {
                PaintLayer(frame,end+1,frame.Commands.Length,1);
                gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer,0);
                gl.BlitFramebuffer(0,0,width,height,0,0,width,height,ClearBufferMask.ColorBufferBit,BlitFramebufferFilter.Nearest);
            }
        }
        if (Timing != null)
        {
            gl.QueryCounter(timers[2 * slot + 1], QueryCounterTarget.Timestamp);
            sampleIds[slot] = frame.Id.Frame;
        }
        if (Capture is { } capture)
        {
            // Read the back buffer after the blit so a flipped or skipped
            // copy cannot pass on the strength of the offscreen FBO alone.
            gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, 0);
            // Read only in the verification run. Store the rows in the
            // common top-down BGRA format used by the PNG comparator.
            int stride = width * 4;
            if (Timing != null) Timing.Trace.Captures++;
            var bytes = plan == null ? new byte[stride * height] : CaptureBuffer.Size(ref plan.Buffer.BottomUp, stride * height);
            fixed (byte* p = bytes)
                gl.ReadPixels(0, 0, (uint)width, (uint)height, PixelFormat.Bgra, PixelType.UnsignedByte, p);
            var result = plan == null ? new byte[bytes.Length] : CaptureBuffer.Size(ref plan.Buffer.Frame, bytes.Length);
            for (int y = 0; y < height; y++)
                Array.Copy(bytes, y * stride, result, (height - y - 1) * stride, stride);
            capture(result);
        }
        pending[slot] = gl.FenceSync(SyncCondition.SyncGpuCommandsComplete, 0u);
        if (pending[slot] == 0) throw new OutputFault("fence", "GL fence");
        slot ^= 1;
        Check("render");
        long submitted = Stopwatch.GetTimestamp();
        if (Timing != null) Timing.Submitted = submitted;
        if (plan?.Loss("submitted") == KNE.Graphics.Abstractions.OutputLoss.Device)
        {
            // Complete real work before simulating a dead context. The
            // actual GL_CONTEXT_LOST branch never calls Finish.
            gl.Finish();
            lost = true;
            context2D?.AbandonContext(false);
            throw new OutputFault("submitted", "GL_CONTEXT_LOST (injected)");
        }
        plan?.Step("submitted");
        window.Swap();
        plan?.Step("present");
        LastTicks = (waited - begin, 0, submitted - waited, Stopwatch.GetTimestamp() - submitted);
    }

    private void ReleaseScene()
    {
        ReleaseSkia();
        // A lost context retires the names when SDL destroys it.
        if (!lost && framebuffer != 0) gl.DeleteFramebuffer(framebuffer);
        Resources.Dispose();
        if (lost) return;
        foreach (var timer in timers) if (timer != 0) gl.DeleteQuery(timer);
        foreach (var sync in pending) if (sync != 0) gl.DeleteSync(sync);
        if (vao != 0) gl.DeleteVertexArray(vao);
        if (program != 0) gl.DeleteProgram(program);
    }
}
