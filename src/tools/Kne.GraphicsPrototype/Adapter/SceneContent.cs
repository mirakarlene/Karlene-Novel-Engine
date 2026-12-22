// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using System.Globalization;
using KNE;
using Kne.GraphicsPrototype.Drawing;

namespace Kne.GraphicsPrototype.Adapter;

// The host resolves these descriptors once per resource revision. A drawing
// consumer can look up an opaque asset, never a project path or a Lua object.
public sealed record Texture(string Id, int Width, int Height);
public sealed record ProgramAsset(string Id, Filter Filter);
public sealed record SceneResources(long Revision,
    ImmutableDictionary<string, Texture> Images,
    ImmutableDictionary<string, ProgramAsset> Programs,
    ImmutableDictionary<string, ImmutableArray<Draw>> Screens)
{
    public static SceneResources Empty { get; } = new(0, ImmutableDictionary<string, Texture>.Empty,
        ImmutableDictionary<string, ProgramAsset>.Empty, ImmutableDictionary<string, ImmutableArray<Draw>>.Empty);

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
    // Supplied by the host. A preview need not have game controls.
    public ImmutableArray<Caption> Footer { get; init; } = [];
}

public sealed record Answer(int Index, ChoiceOptionState Option, Rect Bounds);
public sealed record SceneContent(ImmutableArray<Draw> Commands, ImmutableArray<Answer> Answers,
    ChoiceTimerState? Timer, ImmutableArray<string> Screens, bool ReturnToMenu)
{
    internal int Body { get; init; } = -1;
    internal int Editor { get; init; } = -1;
    internal bool Password { get; init; }
    internal bool Suffix { get; init; }
    internal ImmutableArray<int> Boundaries { get; init; } = [];

    // Keep source text, styles and placement stable for an entire publication.
    // Only the two volatile slots may change on a repaint. A shader-only tick
    // shares the original immutable array, including its text and images.
    internal ImmutableArray<Draw> At(PresentationFrame frame)
    {
        var result = Commands;
        if (Body >= 0 && frame.VisibleCharacters is int visible)
        {
            var draw = result[Body];
            var text = (Text)draw.Paint;
            int count = Math.Clamp(visible, 0, Boundaries.Length - 1);
            int start = Suffix ? Boundaries[^(count + 1)] : 0;
            int end = Suffix ? text.Value.Length : Boundaries[count];
            result = result.SetItem(Body, draw with { Paint = text with { Start = start, Length = end - start } });
        }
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
