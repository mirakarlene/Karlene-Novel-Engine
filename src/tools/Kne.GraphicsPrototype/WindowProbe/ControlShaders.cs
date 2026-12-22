// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using Graphics.Abstractions;

namespace Kne.GraphicsPrototype.WindowProbe;

// Only the two recorded three-node graphs are supported. Keep the compiler's
// node bodies, UVs and premultiplication. Adapt its bindings to Scene.frag.
internal static class ControlShaders
{
    internal static string Source()
    {
        using var reader = new StreamReader(typeof(ControlShaders).Assembly.GetManifestResourceStream("Scene.frag")!);
        string template = reader.ReadToEnd();
        string graph = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "C", "negative.kneshader"));
        try
        {
            Compile(graph.Replace("ShaderInvert", "ShaderGrayscale"), false);
            throw new InvalidDataException("Accepted unsupported graph");
        }
        catch (NotSupportedException) { }
        const string binding = """
            #define KNE_CONTROLS
            #define kneFrame vec4(p.fill.x,p.viewport.x,p.fill.y,0.0)
            vec4 kne_sample(vec2 coord) {
                // The accepted graphs are pointwise. Fetch the same source
                // pixel even when evaluating the two physical scanline rows
                // of a projected WPF diagnostic. gl_FragCoord matches the
                // attachment origin on both APIs.
                vec4 c = texelFetch(source,ivec2(gl_FragCoord.xy),0);
                return vec4(c.a>0.00001?c.rgb/c.a:vec3(0),c.a);
            }
            """;
        return template.Replace("// KNE_EFFECTS", binding + "\n" + Compile(graph, false) + "\n" +
            Compile(graph.Replace("ShaderInvert", "ShaderScanlines"), true));
    }

    private static string Compile(string json, bool motion)
    {
        var graph = GraphDocument.Parse(json);
        var operation = motion ? ScriptNodeKind.ShaderScanlines : ScriptNodeKind.ShaderInvert;
        if (!graph.Nodes.Select(n => n.Kind).SequenceEqual([ScriptNodeKind.ShaderTexture, operation, ScriptNodeKind.ShaderOutput]))
            throw new NotSupportedException("Expected Texture → Invert/Scanlines → Output");
        if (graph.Nodes[0].Shader!.Inputs.Count != 0 ||
            graph.Nodes[1].Shader!.Inputs["Color"].Node != graph.Nodes[0].Id ||
            graph.Nodes[2].Shader!.Inputs["Color"].Node != graph.Nodes[1].Id)
            throw new NotSupportedException("Expected unmodified scene UVs and a direct chain");
        var program = ShaderCompiler.Compile(graph, "game/negative.kneshader");
        if (program.Target != "scene" || program.IsIdentity || program.Animated != motion ||
            program.Parameters.Count != 0 || program.ActivationScript.Length != 0)
            throw new NotSupportedException("Unsupported control shader");
        const string begin = "void main(){if(any(isnan(fsUv)))discard;";
        const string end = "outputColor=vec4(c.rgb*c.a,c.a)*fsColor;}";
        int first = program.Glsl.IndexOf("// block ", StringComparison.Ordinal);
        if (first < 0 || !program.Glsl.Contains(begin) || !program.Glsl.EndsWith(end, StringComparison.Ordinal))
            throw new NotSupportedException("Shader compiler ABI changed");
        string name = motion ? "movingScene" : "invertScene";
        return program.Glsl[first..].Replace("kne_n", name + "_n")
            .Replace(begin, "vec4 " + name + "(vec2 fsUv){").Replace(end, "return vec4(c.rgb*c.a,c.a);}");
    }

    internal static System.Numerics.Vector4 Stage(DrawingFrame frame)
    {
        var p = frame.Projection;
        return new((float)p.Left, (float)p.Top, (float)(1280 * p.ScaleX), (float)(720 * p.ScaleY));
    }

    internal static float Mode(DrawingFrame frame, bool enabled)
    {
        if (frame.Commands.IsEmpty || frame.Commands[^1].Paint is not ApplyProgram filter) return 0;
        var last = frame.Commands[^1];
        if (!enabled || filter.Source != "scene" || !filter.Textures.IsEmpty || !filter.Parameters.IsEmpty || filter.Program != new Asset("negative", 1) ||
            last.Bounds != new Rect(0, 0, 1280, 720) || last.Bounds != last.Clip)
            throw new NotSupportedException("Expected a full scene filter at the end");
        return (filter.EntryPoint, filter.UsesTime) switch
        {
            ("invertScene", false) => 3,
            ("movingScene", true) => 4,
            _ => throw new NotSupportedException("Unknown filter")
        };
    }
}
