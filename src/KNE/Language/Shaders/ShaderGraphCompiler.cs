// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text;
using Veldrid.SPIRV;

namespace KNE;

/// <summary>Portable source and the presentation target of a validated shader graph.</summary>
public sealed record CompiledShaderGraph(string Glsl, string Target, string Screen, bool Animated, IReadOnlyList<ExposedShaderParameter> Parameters)
{
    /// <summary>True only when the output is an unmodified source texture, so presentation can bypass the GPU.</summary>
    public bool IsIdentity { get; init; }
    /// <summary>Host plugin commands evaluated in the game coroutine when this shader is explicitly invoked.</summary>
    public string ActivationScript { get; init; } = "";
    /// <summary>Translates the same vertex/fragment pair to HLSL using SPIRV-Cross.</summary>
    public string ToHlsl() => SpirvCompilation.CompileVertexFragment(Encoding.UTF8.GetBytes(NativeGraphicsRenderer.VertexShader), Encoding.UTF8.GetBytes(Glsl), CrossCompileTarget.HLSL).FragmentShader;
}

/// <summary>Compiles bounded acyclic data-flow graphs to portable fragment source.</summary>
public static class ShaderGraphCompiler
{
    public static VisualScript Create() => VisualScript.FromGraphDocument(ShaderCompiler.Create());

    public static CompiledShaderGraph Compile(VisualScript graph, string root, string? sourcePath = null, IReadOnlyDictionary<string, double[]>? exposed = null)
        => CompileSnapshot(graph,root,sourcePath,exposed,null);

    // The editor can freeze the transitive sources it actually validated
    // for the second backend. Do not enumerate or reread project files.
    internal static CompiledShaderGraph CompileSnapshot(VisualScript graph,string root,string? sourcePath,
        IReadOnlyDictionary<string,double[]>? exposed,IDictionary<string,string>? sources)
    {
        ArgumentNullException.ThrowIfNull(graph);
        string Key(string file) => Path.GetRelativePath(root, file).Replace('\\', '/');
        string? key = sourcePath == null ? null : Key(PathSafety.EnsureInside(root, sourcePath));
        var result = ShaderCompiler.Compile(graph, key, Resolve, exposed, node => ((ScriptNode)node).Title);
        return new(result.Glsl, result.Target, result.Screen, result.Animated, result.Parameters)
        {
            IsIdentity = result.IsIdentity, ActivationScript = result.ActivationScript
        };

        ShaderInclude Resolve(GraphNodeData container)
        {
            var node = (ScriptNode)container;
            InvalidDataException Error(string reason) =>
                new($"Шейдер, блок «{node.Title}» ({node.Id}): {reason}.") { Data={["KNE.Shader.NodeId"]=node.Id} };

            if (!ScriptPaths.IsShaderPath(node.Path)) throw Error("выберите файл .kneshader");
            string path = PathSafety.ResolveRelative(root, node.Path);
            string relative = Key(path);
            if (!EngineLaunch.PluginsEnabled && EngineLaunch.IsPluginPath(relative))
                throw Error("шейдерные контейнеры из plugins отключены безопасным режимом");

            // The compiler checks the active include chain before asking the host to read.
            return new(relative, () =>
            {
                if (new FileInfo(path).Length > 2 * 1024 * 1024) throw Error("файл больше 2 МБ");
                if (sources!=null && sources.TryGetValue(relative,out var cached)) return VisualScript.Parse(cached);
                string text=File.ReadAllText(path);
                if (sources!=null) sources[relative]=text;
                return VisualScript.Parse(text);
            });
        }
    }
}
