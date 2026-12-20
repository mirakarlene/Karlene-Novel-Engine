// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

public sealed record ShaderArgument(string Key, double Default, double Min = -10000, double Max = 10000);

public static class ShaderCommands
{
    public static bool IsShader(ScriptNodeKind kind) => kind >= ScriptNodeKind.ShaderContainer && kind <= ScriptNodeKind.ShaderOutput;
    public static bool IsPlugin(ScriptNodeKind kind) => kind is ScriptNodeKind.IncludeLua or ScriptNodeKind.IncludeCs or ScriptNodeKind.Script;
    public static bool CanPlace(ScriptNodeKind kind, bool shaderGraph) => kind == ScriptNodeKind.ShaderContainer || IsPlugin(kind) || IsShader(kind) == shaderGraph;

    private static readonly Dictionary<ScriptNodeKind, string[]> InputsByKind = new()
    {
        [ScriptNodeKind.ShaderContainer] = ["UV"],
        [ScriptNodeKind.ShaderTexture] = ["UV"],
        [ScriptNodeKind.ShaderUv] = [],
        [ScriptNodeKind.ShaderTime] = [],
        [ScriptNodeKind.ShaderScreenPosition] = [],
        [ScriptNodeKind.ShaderFloat] = [],
        [ScriptNodeKind.ShaderVector] = [],
        [ScriptNodeKind.ShaderColor] = [],
        [ScriptNodeKind.ShaderTilingOffset] = ["UV"],
        [ScriptNodeKind.ShaderRotate] = ["UV"],
        [ScriptNodeKind.ShaderPolar] = ["UV"],
        [ScriptNodeKind.ShaderFlipbook] = ["UV", "Time"],
        [ScriptNodeKind.ShaderTwirl] = ["UV"],
        [ScriptNodeKind.ShaderSimplex] = ["UV"],
        [ScriptNodeKind.ShaderVoronoi] = ["UV"],
        [ScriptNodeKind.ShaderCheckerboard] = ["UV"],
        [ScriptNodeKind.ShaderLinearGradient] = ["UV", "A", "B"],
        [ScriptNodeKind.ShaderRadialGradient] = ["UV", "A", "B"],
        [ScriptNodeKind.ShaderSplit] = ["Color"],
        [ScriptNodeKind.ShaderCombine] = ["R", "G", "B", "A"],
        [ScriptNodeKind.ShaderHueShift] = ["Color"],
        [ScriptNodeKind.ShaderSaturation] = ["Color"],
        [ScriptNodeKind.ShaderContrast] = ["Color"],
        [ScriptNodeKind.ShaderBrightness] = ["Color"],
        [ScriptNodeKind.ShaderInvert] = ["Color"],
        [ScriptNodeKind.ShaderGrayscale] = ["Color"],
        [ScriptNodeKind.ShaderPosterize] = ["Color"],
        [ScriptNodeKind.ShaderGaussianBlur] = ["Color"],
        [ScriptNodeKind.ShaderBoxBlur] = ["Color"],
        [ScriptNodeKind.ShaderMotionBlur] = ["Color"],
        [ScriptNodeKind.ShaderBloom] = ["Color"],
        [ScriptNodeKind.ShaderChromatic] = ["Color"],
        [ScriptNodeKind.ShaderVignette] = ["Color"],
        [ScriptNodeKind.ShaderScanlines] = ["Color"],
        [ScriptNodeKind.ShaderLensDistortion] = ["Color"],
        [ScriptNodeKind.ShaderPixelate] = ["Color"],
        [ScriptNodeKind.ShaderSharpen] = ["Color"],
        [ScriptNodeKind.ShaderSobel] = ["Color"],
        [ScriptNodeKind.ShaderDithering] = ["Color"],
        [ScriptNodeKind.ShaderMix] = ["A", "B", "T"],
        [ScriptNodeKind.ShaderAdd] = ["A", "B"],
        [ScriptNodeKind.ShaderSubtract] = ["A", "B"],
        [ScriptNodeKind.ShaderMultiply] = ["A", "B"],
        [ScriptNodeKind.ShaderScreen] = ["A", "B"],
        [ScriptNodeKind.ShaderStep] = ["Value", "Edge"],
        [ScriptNodeKind.ShaderSmoothstep] = ["Value", "Min", "Max"],
        [ScriptNodeKind.ShaderOutput] = ["Color"],
    };

    // Host definitions expose mutable arrays. Never let edits change another graph's schema.
    public static string[] Inputs(ScriptNodeKind kind) => [.. InputsByKind[kind]];
    private static readonly CommandPort[] ValuePort = [new(OutputSlot.Shader, "Значение")];
    private static readonly CommandPort[] Channels = [new(OutputSlot.Shader, "R"), new(OutputSlot.Shader, "G", 1),
        new(OutputSlot.Shader, "B", 2), new(OutputSlot.Shader, "A", 3)];
    internal static CommandPort[] OutputPorts(ScriptNodeKind kind) => kind switch
    {
        ScriptNodeKind.ShaderOutput => [],
        ScriptNodeKind.ShaderSplit => Channels,
        _ => ValuePort
    };

    public static string[] Outputs(ScriptNodeKind kind) => Array.ConvertAll(OutputPorts(kind), port => port.Label);

    public static double Value(GraphNodeData node, string key) =>
        node.Shader != null && node.Shader.Values.TryGetValue(key, out double value)
            ? value : Parameters(node.Kind).First(p => p.Key == key).Default;

    public static IReadOnlyList<ShaderArgument> Parameters(ScriptNodeKind kind) => kind switch
    {
        ScriptNodeKind.ShaderFloat => [new("x", .5), new("min", 0), new("max", 1)],
        ScriptNodeKind.ShaderVector => [new("x", 1), new("y", 1), new("z", 0), new("w", 0)],
        ScriptNodeKind.ShaderColor => [new("x", 1, 0, 1), new("y", .5, 0, 1), new("z", 1, 0, 1), new("w", 1, 0, 1)],
        ScriptNodeKind.ShaderTilingOffset => [new("x", 1), new("y", 1), new("z", 0), new("w", 0)],
        ScriptNodeKind.ShaderRotate => [new("amount", 0)],
        ScriptNodeKind.ShaderFlipbook => [new("columns", 4, 1, 64), new("rows", 4, 1, 64), new("speed", 8, 0, 144)],
        ScriptNodeKind.ShaderTwirl => [new("amount", 2)],
        ScriptNodeKind.ShaderSimplex or ScriptNodeKind.ShaderVoronoi or ScriptNodeKind.ShaderCheckerboard => [new("scale", 8, .001, 1000)],
        ScriptNodeKind.ShaderPosterize or ScriptNodeKind.ShaderDithering => [new("levels", 8, 2, 256)],
        ScriptNodeKind.ShaderGaussianBlur or ScriptNodeKind.ShaderBoxBlur or ScriptNodeKind.ShaderBloom => [new("amount", 3, 0, 64), new("quality", 2, 1, 4), new("threshold", .7, 0, 1)],
        ScriptNodeKind.ShaderMotionBlur => [new("x", 8, -128, 128), new("y", 0, -128, 128), new("quality", 8, 2, 16)],
        ScriptNodeKind.ShaderChromatic => [new("amount", 2, 0, 64)],
        ScriptNodeKind.ShaderPixelate => [new("amount", 8, 1, 256)],
        ScriptNodeKind.ShaderSaturation or ScriptNodeKind.ShaderContrast or ScriptNodeKind.ShaderBrightness => [new("amount", 1, 0, 8)],
        ScriptNodeKind.ShaderHueShift => [new("amount", .2, -10, 10)],
        ScriptNodeKind.ShaderVignette or ScriptNodeKind.ShaderScanlines or ScriptNodeKind.ShaderSharpen or ScriptNodeKind.ShaderLensDistortion => [new("amount", .4, -4, 4)],
        _ => []
    };
}
