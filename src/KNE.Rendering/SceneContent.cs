// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using System.Globalization;
using KNE;
using KNE.Graphics.Abstractions;

namespace KNE.Rendering;

// The host resolves these descriptors once per resource revision. A drawing
// consumer can look up an opaque asset, never a project path or a Lua object.
public sealed record Texture(string Id, int Width, int Height, string Variant = "original", ColorFormat Format = default)
{
    public long? ContentRevision { get; init; }
}
public sealed record ProgramAsset(string Id, string EntryPoint, bool UsesTime = false)
{
    public EffectKernel? Kernel { get; init; }
    public bool Identity { get; init; }
    public string Source { get; init; } = "scene";
    public ImmutableArray<TextureBinding> Textures { get; init; } = [];
    public ImmutableArray<Uniform> Parameters { get; init; } = [];
}
public sealed record SceneResources(long Revision,
    ImmutableDictionary<string, Texture> Images,
    ImmutableDictionary<string, ProgramAsset> Programs,
    ImmutableDictionary<string, ImmutableArray<Draw>> Screens)
{
    // Optional host screen, already translated to logical stage commands.
    // Replacing the immutable binding invalidates layout without a Lua turn.
    public ImmutableArray<Draw> Overlay { get; init; } = [];
    // Optional host controls below the 1280x720 stage, in the same logical
    // units. The gameplay coordinate system and input projection stay paired.
    public double BottomInset { get; init; }
    public ImmutableArray<Draw> Modal { get; init; } = [];
    // Menus replace gameplay controls. Prompts instead retain the current
    // picture beneath their scrim, including the pending editor.
    public bool HideDialogue { get; init; }

    public static SceneResources Empty { get; } = new(0, ImmutableDictionary<string, Texture>.Empty,
        ImmutableDictionary<string, ProgramAsset>.Empty, ImmutableDictionary<string, ImmutableArray<Draw>>.Empty);

    public string Project { get; init; } = "prototype";
    public ColorFormat Format { get; init; }
    internal Asset ImageKey(Texture texture) => new(texture.Id, Revision, Project, texture.Variant);
    internal Asset ProgramKey(ProgramAsset program) => new(program.Id, Revision, Project);

    internal ResourceTable Bind()
    {
        var requests = ImmutableDictionary.CreateBuilder<Asset, TextureRequest>();
        foreach (var texture in Images.Values)
        {
            var key = ImageKey(texture);
            var request = new TextureRequest(key, texture.Width, texture.Height, texture.Format)
                { ContentRevision = texture.ContentRevision };
            if (requests.TryGetValue(key, out var existing) && existing != request)
                throw new InvalidDataException("Conflicting texture descriptors: " + texture.Id);
            requests[key] = request;
        }
        return new(Project, Revision, requests.ToImmutable(), Programs.Values.Select(ProgramKey).ToImmutableHashSet())
        {
            Kernels = Programs.Values.Where(p => p.Kernel != null).Select(p => p.Kernel!).DistinctBy(k => k.Key)
                .ToImmutableDictionary(k => k.Key)
        };
    }

    internal static string Key(string value)
    {
        string key = value.Replace('\\', '/');
        return key.StartsWith("$PROJECT/", StringComparison.Ordinal) ? key[9..] : key;
    }
}

public sealed record Caption(string Text, double Advance, bool Enabled);

public sealed record SceneTheme(int CharacterWidth = 420, int Height = 240, int Margin = 28, int Padding = 24,
    int FontSize = 24, string Font = "Segoe UI", uint Panel = 0xED21162F, uint Border = 0xFF8E60B5,
    uint Name = 0xFFD3ACFF, uint Foreground = 0xFFF5EEFF)
{
    public uint Button { get; init; } = 0xEB3C2654;
    public bool Animate { get; init; } = true;
    public bool PostProcessing { get; init; } = true;
    public Backdrop? Backdrop { get; init; }
    public string? BackgroundImage { get; init; }
    public string? BackgroundColor { get; init; }
    internal bool UsesDefault(string color) => BackgroundColor == null || BackgroundColor == color;
    // Supplied by the host. A preview need not have game controls.
    public ImmutableArray<Caption> Footer { get; init; } = [];
}

public sealed record Backdrop(PatternKind Kind, uint Ink, double Amplitude, double Speed);

public sealed record InlineTarget(int Start,int Length,string? Link,string? Tooltip, string? Spoiler = null);
public sealed record Answer(int Index, ChoiceOptionState Option, Rect Bounds);
public sealed record SceneContent(ImmutableArray<Draw> Commands, ImmutableArray<Answer> Answers,
    ChoiceTimerState? Timer, ImmutableArray<string> Screens, bool ReturnToMenu)
{
    public ImmutableArray<InlineTarget> InlineTargets { get; init; } = [];

    public InlineTarget? TargetAt(DrawingFrame frame, ITextMetrics typography, double x, double y)
    {
        if (InlineTargets.IsEmpty || Body < 0 || Body >= frame.Commands.Length) return null;
        var draw = frame.Commands[Body];
        if (draw.Paint is not Text text || Commands[Body].Paint is not Text source || source.Value != text.Value) return null;
        var hit = typography.Measure(draw.Bounds,text).Hit(draw,frame.Projection,x,y);
        return hit is { } h ? InlineTargets.FirstOrDefault(action => h.Start >= action.Start &&
            h.Start + h.Length <= action.Start + action.Length) : null;
    }

    internal SceneSnapshot Visuals { get; init; } = SceneSnapshot.Empty;
    internal long UiRevision { get; init; }
    internal int Countdown { get; init; } = -1;
    internal int Body { get; init; } = -1;
    internal int Editor { get; init; } = -1;
    internal bool Password { get; init; }
    internal bool Suffix { get; init; }
    internal ImmutableArray<int> Boundaries { get; init; } = [];

    // Keep source text, styles and placement stable for an entire publication.
    // Only the two volatile slots may change on a repaint. A shader-only tick
    // shares the original immutable array, including its text and images.
    internal ImmutableArray<Draw> At(PresentationFrame frame, ImmutableArray<Draw> posed)
    {
        var result = posed;
        if (Countdown >= 0 && Timer is { Seconds: > 0 } timer)
        {
            // Only project the countdown. Expiry and auto-selection remain
            // authoritative in the session, even on delayed or paused frames.
            var draw = result[Countdown];
            var seconds = Math.Clamp(timer.RemainingSeconds - frame.Elapsed.TotalSeconds, 0, timer.Seconds);
            if (draw.Paint is Text label)
            {
                string value = seconds.ToString("0.0", CultureInfo.InvariantCulture) + " с";
                draw = draw with { Paint = label with { Value = value, Length = value.Length } };
            }
            else draw = draw with { Bounds = draw.Bounds with { Width = draw.Bounds.Width * (seconds / timer.Seconds) } };
            result = result.SetItem(Countdown, draw);
        }
        if (Body >= 0 && frame.VisibleCharacters is int visible)
        {
            var draw = result[Body];
            var text = (Text)draw.Paint;
            int count = Math.Clamp(visible, 0, Boundaries.Length - 1);
            int start = Suffix ? Boundaries[^(count + 1)] : 0;
            int end = Suffix ? text.Value.Length : Boundaries[count];
            if (start != text.Start || end - start != text.Length)
                result = result.SetItem(Body, draw with { Paint = text with { Start = start, Length = end - start } });
        }
        // An adapter can supply its own legacy body command. New story
        // labels keep the validated command array across animation ticks.
        if (Body >= 0 && result[Body].Paint is Text { Motion: not null, UseFrameTime: false } animated)
            result = result.SetItem(Body,result[Body] with { Paint = animated with { Seconds = frame.Elapsed.TotalSeconds } });
        if (Editor >= 0 && frame.Draft.Length > 0)
        {
            var draw = result[Editor];
            string value = Password ? new string('●', StringInfo.ParseCombiningCharacters(frame.Draft).Length) : frame.Draft;
            var text = (Text)draw.Paint;
            result = result.SetItem(Editor, draw with { Paint = text with { Value = value, Length = value.Length } });
        }
        return result;
    }
}
