// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;

namespace KNE.Graphics.Abstractions;

// Targets have the frame's physical extent. A pass starts with a clear
// or the complete preceding target. The last output is the sole result.
public readonly record struct RenderTarget(int Id, ColorFormat Format);
public readonly record struct FramePass(RenderTarget Output, RenderTarget? Source, int First, int Count);

public sealed record ResourceTable(string Project, long Revision,
    ImmutableDictionary<Asset, TextureRequest> Textures, ImmutableHashSet<Asset> Programs)
{
    public ImmutableDictionary<Asset,EffectKernel> Kernels { get; init; } = ImmutableDictionary<Asset,EffectKernel>.Empty;
    public static ResourceTable Empty { get; } = new("prototype", 0,
        ImmutableDictionary<Asset, TextureRequest>.Empty, ImmutableHashSet<Asset>.Empty);
}

public sealed class FramePlan
{
    public ImmutableArray<Draw> Commands { get; }
    public ImmutableArray<FramePass> Passes { get; }
    public ImmutableArray<TextureRequest> Textures { get; }
    public RenderTarget Result => Passes[^1].Output;

    private readonly ResourceTable resources;
    public IReadOnlyDictionary<Asset,EffectKernel> Kernels => resources.Kernels;
    public string Project => resources.Project;
    public long Revision => resources.Revision;
    private FramePlan(ImmutableArray<Draw> commands, ImmutableArray<FramePass> passes,
        ImmutableArray<TextureRequest> textures, ResourceTable resources) =>
        (Commands, Passes, Textures, this.resources) = (commands, passes, textures, resources);

    public FramePlan WithCommands(ImmutableArray<Draw> commands)
    {
        if (commands == Commands) return this;
        if (commands.IsDefault || commands.Length != Commands.Length) return Compose(commands, resources, Result.Format);
        // A pose can reuse the validated passes and resident texture requests.
        // Fall back to complete validation for any new binding, label or filter.
        for (int i = 0; i < commands.Length; i++)
        {
            ref readonly var next = ref commands.ItemRef(i);
            ref readonly var old = ref Commands.ItemRef(i);
            if (!ValidDraw(next)) throw new InvalidDataException($"Draw {i}: geometry or blend");
            if (next.Blend != old.Blend) return Compose(commands, resources, Result.Format);
            if (ReferenceEquals(next.Paint,old.Paint)) continue;
            if (next.Paint is Image image && old.Paint is Image prior &&
                image.Texture == prior.Texture && double.IsFinite(image.Angle)) continue;
            if (next.Paint is Pattern pattern && old.Paint is Pattern && ValidPattern(pattern)) continue;
            return Compose(commands, resources, Result.Format);
        }
        return new(commands,Passes,Textures,resources);
    }

    private static bool ValidDraw(in Draw draw) =>
        Valid(draw.Bounds) && Valid(draw.Clip) && draw.Opacity is >=0 and <=1 &&
        draw.GroupOpacity is >=0 and <=1 && Enum.IsDefined(draw.Blend) && !string.IsNullOrWhiteSpace(draw.Layer);

    private static bool ValidPattern(Pattern pattern) => Enum.IsDefined(pattern.Kind) &&
        double.IsFinite(pattern.Phase) && double.IsFinite(pattern.Amplitude);

    public static FramePlan Compose(ImmutableArray<Draw> commands, ResourceTable resources, ColorFormat format = default)
    {
        if (commands.IsDefault) throw new InvalidDataException("Missing commands");
        var passes = ImmutableArray.CreateBuilder<FramePass>();
        int start = 0;
        void Emit(int end)
        {
            passes.Add(new(new(passes.Count, format), passes.Count == 0 ? null : passes[^1].Output, start, end-start));
            start = end;
        }

        // Reading a target while writing it is not portable. Split each
        // program into its own pass, then resume normal overlay painting.
        for (int i = 0; i < commands.Length; i++)
        {
            if (commands[i].Paint is not ApplyProgram) continue;
            if (start < i) Emit(i);
            Emit(i+1);
        }
        if (start < commands.Length || commands.IsEmpty) Emit(commands.Length);
        return Create(commands, passes.ToImmutable(), resources);
    }

    public static FramePlan Create(ImmutableArray<Draw> commands, ImmutableArray<FramePass> passes, ResourceTable resources)
    {
        if (commands.IsDefault || passes.IsDefaultOrEmpty || string.IsNullOrWhiteSpace(resources.Project) || resources.Revision < 0)
            throw new InvalidDataException("Invalid frame inputs");
        var outputs = new HashSet<int>();
        var requests = ImmutableArray.CreateBuilder<TextureRequest>();
        var seen = new HashSet<Asset>();
        int cursor = 0;
        for (int i = 0; i < passes.Length; i++)
        {
            var pass = passes[i];
            var output = pass.Output;
            if (output.Id < 0 || !outputs.Add(output.Id) || !Enum.IsDefined(output.Format.Encoding) ||
                output.Format.Alpha != AlphaMode.Premultiplied)
                throw new InvalidDataException($"Pass {i}: invalid or reused output");
            // A linear composition has one live predecessor. Requiring its
            // exact descriptor also rejects forward references, cycles and
            // a read through a different format without a conversion pass.
            RenderTarget? expected = i == 0 ? null : passes[i-1].Output;
            if (pass.Source != expected || pass.Source is { } source && source.Format != output.Format)
                throw new InvalidDataException($"Pass {i}: source");
            if (pass.First != cursor || pass.Count < 0 || pass.Count > commands.Length-cursor ||
                pass.Count == 0 && (passes.Length != 1 || !commands.IsEmpty))
                throw new InvalidDataException($"Pass {i}: command range");
            for (int j = 0; j < pass.Count; j++,cursor++)
            {
                var draw = commands[cursor];
                if (!ValidDraw(draw))
                    throw new InvalidDataException($"Draw {cursor}: geometry or blend");
                switch (draw.Paint)
                {
                    case ApplyProgram fx:
                        if (pass.Source == null || pass.Count != 1 || draw.Blend != BlendMode.Replace ||
                            !Current(fx.Program) || !resources.Programs.Contains(fx.Program) ||
                            string.IsNullOrWhiteSpace(fx.EntryPoint) || string.IsNullOrWhiteSpace(fx.Source) ||
                            fx.Textures.IsDefault || fx.Parameters.IsDefault)
                            throw new InvalidDataException($"Draw {cursor}: program or input");
                        var names = new HashSet<string>(StringComparer.Ordinal) { fx.Source };
                        foreach (var binding in fx.Textures)
                        {
                            if (string.IsNullOrWhiteSpace(binding.Name) || !names.Add(binding.Name))
                                throw new InvalidDataException($"Draw {cursor}: sampler");
                            Require(binding.Texture);
                        }
                        foreach (var p in fx.Parameters)
                            if (string.IsNullOrWhiteSpace(p.Name) || !names.Add(p.Name) ||
                                p.Values.IsDefaultOrEmpty || p.Values.Any(v => !double.IsFinite(v)))
                                throw new InvalidDataException($"Draw {cursor}: uniform");
                        break;
                    case Pattern pattern when ValidPattern(pattern): break;
                    case Image image when double.IsFinite(image.Angle):
                        Require(image.Texture);
                        break;
                    case Text text when text.Value != null && !text.Spans.IsDefault &&
                        Range(text.Value, text.Start, text.Length) && double.IsFinite(text.Seconds) &&
                        (text.Motion == null || text.Motion.Speed is > 0 and < double.PositiveInfinity) && text.Size > 0 && double.IsFinite(text.Size) &&
                        (text.CaptionAdvance == null || text.CaptionAdvance is >= 0 and < double.PositiveInfinity) &&
                        text.DisplayScale is >= 0 and < double.PositiveInfinity &&
                        double.IsFinite(text.ViewportTop) && double.IsFinite(text.ViewportLeft) &&
                        text.LineHeight > 0 && double.IsFinite(text.LineHeight + text.Indent + text.Left + text.Right):
                        foreach (var span in text.Spans)
                            if (!Range(text.Value, span.Start, span.Length) || !double.IsFinite(span.Size) || span.Size <= 0 || !double.IsFinite(span.Spacing) ||
                                span.Decoration is { } ink && (!double.IsFinite(ink.Scale + ink.Rotation) || ink.Scale <= 0))
                                throw new InvalidDataException($"Draw {cursor}: text span");
                        break;
                    case Rectangle r when r.Radius >= 0 && r.Thickness >= 0 && double.IsFinite(r.Radius + r.Thickness) &&
                        (r.FillRadius == null || r.FillRadius is >= 0 and < double.PositiveInfinity):
                        break;
                    default: throw new InvalidDataException($"Draw {cursor}: invalid paint");
                }
            }
        }
        if (cursor != commands.Length) throw new InvalidDataException("Incomplete composition");
        return new(commands, passes, requests.ToImmutable(), resources);

        bool Current(Asset key) => key.Project == resources.Project && key.Revision == resources.Revision &&
            !string.IsNullOrWhiteSpace(key.Id) && !string.IsNullOrWhiteSpace(key.Variant);

        void Require(Asset key)
        {
            if (!Current(key) || !resources.Textures.TryGetValue(key, out var texture) || texture.Key != key ||
                texture.ContentRevision < 0 || texture.Width <= 0 || texture.Height <= 0 || !Enum.IsDefined(texture.Format.Encoding) ||
                !Enum.IsDefined(texture.Format.Alpha) || resources.Programs.Contains(key))
                throw new InvalidDataException($"Draw {cursor}: incompatible texture {key.Id}");
            if (seen.Add(key)) requests.Add(texture);
        }
    }

    private static bool Valid(Rect rect) => rect.Width >= 0 && rect.Height >= 0 &&
        double.IsFinite(rect.X + rect.Width) && double.IsFinite(rect.Y + rect.Height);

    private static bool Range(string value, int start, int count) =>
        start >= 0 && count >= 0 && start <= value.Length-count &&
        (start == value.Length || !char.IsLowSurrogate(value[start])) &&
        (start+count == value.Length || !char.IsLowSurrogate(value[start+count]));
}
