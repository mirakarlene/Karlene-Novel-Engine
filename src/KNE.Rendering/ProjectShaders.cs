// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KNE;
using KNE.Graphics.Abstractions;

namespace KNE.Rendering;

// Input is the host's immutable, permission-filtered file snapshot. Neither
// shader includes nor activation scripts can trigger IO from the render thread.
public sealed record ProjectShaders(SceneResources Resources, ImmutableArray<EffectKernel> Kernels);

// One preparation stream per project. Only retain active roots and their
// transitive inputs. Rebinding parameters never reparses unchanged JSON.
public sealed class ProjectShaderCache
{
    private sealed record Entry(string Id, ShaderKernel Kernel, string Source, SortedDictionary<string,string> Inputs);
    private Dictionary<string,Entry> previous = [];
    private (string Path, Entry Program)? first;

    // Build an isolated CPU cache from an explicit host hint. Nothing is
    // published to a live scene. Only the completed cache changes hands.
    // A cancelled or failed attempt cannot poison the active lookup.
    public static Task<(ProjectShaderCache Cache, ProjectShaders Initial)> PrepareFirstAsync(
        SceneResources resources, string path, ImmutableDictionary<string,string> files, CancellationToken token)
    {
        return Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            string key = Key(path);
            var cache = new ProjectShaderCache();
            var program = Compile(key, files, token);
            cache.previous.Add(key, program);
            token.ThrowIfCancellationRequested();
            var initial = cache.Prepare(resources, SceneSnapshot.Empty with { Shaders = [key] }, files);
            token.ThrowIfCancellationRequested();
            // Scene publications before the first effect normally clear
            // previous. Keep exactly one speculative root until first use.
            cache.first = (key, program);
            cache.previous.Clear();
            return (cache, initial);
        }, token);
    }

    public ProjectShaders Prepare(SceneResources resources, SceneSnapshot scene,
        ImmutableDictionary<string,string> files, IReadOnlyDictionary<string,string>? screenNames = null,
        IReadOnlyDictionary<string,double[]>? overrides = null)
    {
        var programs = ImmutableDictionary.CreateBuilder<string,ProgramAsset>(StringComparer.OrdinalIgnoreCase);
        var kernels = ImmutableArray.CreateBuilder<EffectKernel>();
        var next = new Dictionary<string,Entry>();
        // Exit belongs to the outgoing visit. Keep its description in
        // that revision even if the next visit no longer uses the graph.
        IEnumerable<string> Required()
        {
            if (scene.ShaderSuppressions.IsEmpty)
                foreach (string shader in scene.Shaders) yield return shader;
            if (scene.Scene is not { Exited: false } visit) yield break;
            if (visit.Settings.EntryTransition is { Kind: "custom", Duration: > 0, Shader: {} entry }) yield return entry;
            if (visit.Settings.ExitTransition is { Kind: "custom", Duration: > 0, Shader: {} exit }) yield return exit;
        }
        foreach (var path in Required())
        {
            string key = Key(path);
            if (programs.ContainsKey(key)) continue;
            if (!previous.TryGetValue(key,out var entry) && first is { } hint && hint.Path == key)
                entry = hint.Program;
            // A hint and a cache hit both require the complete include set.
            // Bind current uniforms, target and revision even when code matches.
            if (entry == null || !entry.Inputs.All(pair => files.TryGetValue(pair.Key,out var text) && pair.Value == text))
                entry = Compile(key,files);
            next.Add(key,entry);
            var (id,kernel,source,_) = entry;
            var graph = kernel.Graph;
            string target = graph.Target;
            if (target == "screen")
            {
                var screen = screenNames?.FirstOrDefault(pair =>
                    string.Equals(pair.Value.Trim(), graph.Screen.Trim(), StringComparison.OrdinalIgnoreCase)).Key;
                target = "screen:" + (screen ?? graph.Screen.Trim());
            }

            var slots = ImmutableArray.CreateBuilder<Uniform>();
            foreach (var parameter in graph.Parameters)
            {
                double[] values = overrides?.TryGetValue(parameter.Id, out var v) == true ? v : parameter.Values;
                if (values.Length != parameter.Values.Length || values.Any(value =>
                    !double.IsFinite(value) || value < parameter.Minimum || value > parameter.Maximum))
                    throw new InvalidDataException($"Parameter outside range: {parameter.Id}");
                slots.Add(new("kneArg" + slots.Count, [.. values]));
            }
            EffectKernel? effect = graph.IsIdentity ? null :
                new(new(id, resources.Revision, resources.Project),key,source,slots.Count);
            programs.Add(key, new(id, EffectKernel.Entry, graph.Animated)
            {
                Kernel = effect, Source = target, Parameters = slots.ToImmutable(), Identity = graph.IsIdentity
            });
            if (effect != null) kernels.Add(effect);
        }
        previous = next;
        if (next.Count != 0) first = null;
        return new(resources with { Programs = programs.ToImmutable() }, kernels.ToImmutable());
    }

    private static Entry Compile(string key, ImmutableDictionary<string,string> files, CancellationToken token = default)
    {
        var inputs = new SortedDictionary<string,string>(StringComparer.Ordinal);

        GraphDocument Read(string name)
        {
            token.ThrowIfCancellationRequested();
            if (!files.TryGetValue(name, out var text)) throw new InvalidDataException($"Missing include: {name}");
            if (Encoding.UTF8.GetByteCount(text) > 2 * 1024 * 1024) throw new InvalidDataException($"Over 2 MiB: {name}");
            inputs[name] = text;
            try { return GraphDocument.Parse(text); }
            catch (Exception e) when (e is InvalidDataException or JsonException or ArgumentException)
            { throw new InvalidDataException($"{name}: {e.Message}", e); }
        }

        ShaderInclude Resolve(GraphNodeData node)
        {
            string child = Key(node.Path);
            return new(child, () => Read(child));
        }

        ShaderKernel kernel;
        try { kernel = ShaderCompiler.CompileKernel(Read(key), key, Resolve); }
        catch (InvalidDataException e) { throw new InvalidDataException($"{key}: {e.Message}", e); }
        token.ThrowIfCancellationRequested();
        // Length-delimited content, including repeated dependencies only
        // once. Changing a live uniform never changes this program key.
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Append(string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            hash.AppendData(BitConverter.GetBytes(bytes.Length));
            hash.AppendData(bytes);
        }
        Append(EffectKernel.Entry);
        Append(typeof(ShaderCompiler).Module.ModuleVersionId.ToString());
        Append(key);
        foreach (var file in inputs) { Append(file.Key); Append(file.Value); }
        string id = Convert.ToHexString(hash.GetHashAndReset());
        return new(id,kernel,kernel.Graph.IsIdentity ? "" : Source(kernel),inputs);
    }

    private static string Key(string path)
    {
        string key = path.Replace('\\','/');
        if (key.StartsWith("$PROJECT/",StringComparison.Ordinal)) key = key[9..];
        if (!key.EndsWith(".kneshader",StringComparison.OrdinalIgnoreCase) || key.Contains(':') ||
            key.Split('/').Any(s => s is "" or "." or "..")) throw new InvalidDataException("Invalid graph key: " + path);
        return key;
    }

    // Only compiler-owned identifiers and numeric literals reach SkSL.
    // Ganesh lowers the same kernel to SPIR-V or driver GLSL. Coordinates
    // are in top-left physical pixels on both APIs, including the GL FBO.
    private static string Source(ShaderKernel kernel)
    {
        var code = new StringBuilder("""
            uniform shader kneImage;
            uniform float4 kneFrame;
            uniform float4 kneOrigin;
            float4 kne_sample(float2 uv) {
                float4 c = kneImage.eval(uv * kneFrame.yz);
                return float4(c.a > 0.00001 ? c.rgb / c.a : float3(0), c.a);
            }

            """);
        for (int i = 0; i < kernel.Graph.Parameters.Count; i++)
            code.Append("uniform float4 kneArg").Append(i).Append(";\n");
        code.Append(kernel.Functions.Replace("vec2","float2").Replace("vec3","float3").Replace("vec4","float4"));
        return code.Append("half4 main(float2 pixel){ float4 c = clamp(").Append(kernel.Output)
            .Append("(pixel/kneFrame.yz),0.0,1.0);return half4(c.rgb*c.a,c.a);}").ToString();
    }
}
