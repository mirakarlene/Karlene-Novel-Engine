// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json;
using System.Text.Json.Serialization;
#if !KNE_NATIVE_EDITOR
using System.Windows.Media;
#endif

namespace KNE;

// Keep the public host types and the original WPF color grammar for old projects and plugins.
public sealed record CharacterProfile : CharacterData
{
    public CharacterProfile() { }
    internal CharacterProfile(CharacterData source) : base(source) { }

    public void Validate() => ValidateData(NarrativeValidation.Color);
}

public sealed record TextEffectSettings : TextEffectData
{
    public TextEffectSettings() { }
    internal TextEffectSettings(TextEffectData source) : base(source) { }

    public static IReadOnlyList<string> Kinds => EffectKinds;
    public void Validate() => ValidateData(NarrativeValidation.Color);
}

internal static class NarrativeValidation
{
    internal static readonly JsonSerializerOptions JsonOptions = new(EngineSettings.JsonOptions)
    { PropertyNameCaseInsensitive = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 8 };

    internal static void Color(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 40) throw new ArgumentException("Нужен цвет текста.");
#if KNE_NATIVE_EDITOR
        try { EngineSettings.ValidateColor(value); }
#else
        try { _ = (Color)ColorConverter.ConvertFromString(value); }
#endif
        catch (Exception error) when (error is FormatException or NotSupportedException or ArgumentException)
        { throw new ArgumentException("Некорректный цвет текста: " + value, error); }
    }
}
