// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using KNE.Graphics.Abstractions;
using SkiaSharp;

namespace KNE.Graphics.Backends;

// Owned by one render thread. Cache only the portable SkSL compilation.
// Driver programs stay with Ganesh and cannot outlive their GRContext.
internal sealed class EffectLibrary : IDisposable
{
    private sealed record Program(EffectKernel Kernel, SKRuntimeEffect Effect);
    private Dictionary<Asset,Program> current = [];
    private (bool Vulkan, ColorFormat Format) profile;
    internal int Compilations { get; private set; }
    internal Action<long>? OnCompile { get; set; }

    internal bool Publish(ImmutableArray<EffectKernel> kernels, bool vulkan, ColorFormat format, Func<bool> isCurrent)
    {
        if (!isCurrent()) return false;
        Dictionary<Asset,Program> next = [];
        var created = new List<SKRuntimeEffect>();
        try
        {
            var reusable = current.Values.ToDictionary(p => p.Kernel.Key.Id);
            foreach (var k in kernels)
            {
                if (profile == (vulkan,format) && reusable.TryGetValue(k.Key.Id, out var old) &&
                    old.Kernel.Code == k.Code && old.Kernel.Slots == k.Slots)
                {
                    next.Add(k.Key, new(k,old.Effect));
                    continue;
                }
                long begin = OnCompile == null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
                var effect = SKRuntimeEffect.CreateShader(k.Code, out string error)
                    ?? throw new InvalidDataException($"{k.Origin} ({(vulkan ? "Vulkan" : "OpenGL")}, SkSL): {error}");
                created.Add(effect);
                OnCompile?.Invoke(System.Diagnostics.Stopwatch.GetTimestamp() - begin);
                Compilations++;
                next.Add(k.Key, new(k,effect));
            }

            // A file watcher may have published another revision while we
            // compiled a later link. Replace the whole set or none of it.
            if (!isCurrent()) return false;
            var retained = next.Values.Select(p => p.Effect).ToHashSet();
            foreach (var p in current.Values)
                if (!retained.Contains(p.Effect)) p.Effect.Dispose();
            current = next;
            profile = (vulkan,format);
            created.Clear();
            return true;
        }
        finally { foreach (var effect in created) effect.Dispose(); }
    }

    internal void Validate(DrawingFrame frame, bool vulkan)
    {
        if (profile != (vulkan,frame.Plan.Result.Format)) throw new InvalidDataException("Stale effect profile");
        bool ended = false, started = false;
        foreach (var command in frame.Commands)
        {
            if (command.Paint is not ApplyProgram fx) { ended |= started; continue; }
            started = true;
            if (ended || fx.EntryPoint != EffectKernel.Entry || !current.TryGetValue(fx.Program,out var p) ||
                !fx.Textures.IsEmpty || p.Kernel.Slots != fx.Parameters.Length ||
                !(fx.Source is "scene" or "ui" or "background" or "sprite" || fx.Source.StartsWith("screen:",StringComparison.Ordinal)))
                throw new InvalidDataException("Invalid or stale project filter: " + fx.Program.Id);
            for (int i = 0; i < fx.Parameters.Length; i++)
                if (fx.Parameters[i].Name != "kneArg" + i || fx.Parameters[i].Values.Length is not (1 or 4))
                    throw new InvalidDataException("Invalid slot: " + p.Kernel.Origin);
        }
    }

    internal void Filter(SKCanvas canvas, SKImage image, ApplyProgram fx, TimeSpan time, SKRect area)
    {
        var program = current[fx.Program];
        using var sample = image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp,
            new SKSamplingOptions(SKFilterMode.Linear));
        var uniforms = new SKRuntimeEffectUniforms(program.Effect)
        {
            ["kneFrame"] = new float[] { (float)time.TotalSeconds,image.Width,image.Height,0 },
            ["kneOrigin"] = new float[] { area.Left,area.Top,area.Width,area.Height }
        };
        foreach (var arg in fx.Parameters)
        {
            var v = arg.Values;
            float x = (float)v[0];
            uniforms[arg.Name] = v.Length == 1 ? new float[] { x,x,x,x } :
                new float[] { x,(float)v[1],(float)v[2],(float)v[3] };
        }
        var children = new SKRuntimeEffectChildren(program.Effect) { ["kneImage"] = sample };
        using var shader = program.Effect.ToShader(uniforms, children)
            ?? throw new InvalidDataException("Cannot bind shader: " + program.Kernel.Origin);
        using var paint = new SKPaint { Shader = shader, BlendMode = SKBlendMode.Src };
        canvas.DrawRect(0,0,image.Width,image.Height,paint);
    }

    public void Dispose()
    {
        foreach (var p in current.Values) p.Effect.Dispose();
        current.Clear();
    }
}
