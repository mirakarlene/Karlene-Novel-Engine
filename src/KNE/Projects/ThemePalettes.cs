// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE;

public static class ThemePalettes
{
    public static readonly string[] Names = new[] { "violet", "custom" }.Concat(EditorTheme.BuiltInThemes.Select(t => t.Id)).Distinct().ToArray();
    public static void Apply(GameTheme theme, string palette)
    {
        var colors = palette switch
        {
            "violet" => new[] { "#FF201134", "#FF704697", "#FFD3ACFF", "#EB3C2654" },
            "ocean" => new[] { "#FF0D2435", "#FF368AA3", "#FFA5E9FF", "#EB21475C" },
            "rose" => new[] { "#FF321824", "#FF9F5677", "#FFFFB8D4", "#EB562C40" },
            "forest" => new[] { "#FF122A24", "#FF4B9178", "#FFBBE5C2", "#EB284D40" },
            "amber" => new[] { "#FF30251A", "#FFA98748", "#FFFFDCA1", "#EB52402A" },
            "custom" => null,
            _ => null
        };
        if (colors == null && palette != "custom")
        {
            if (!Names.Contains(palette)) throw new ArgumentException("Неизвестная палитра.");
            GamePalette.Apply(theme, new ScreenLayouts(), palette); return;
        }
        theme.Palette = palette;
        if (colors == null) return;
        theme.BackgroundColor = colors[0]; theme.PatternColor = colors[1]; theme.AccentColor = colors[2]; theme.ButtonColor = colors[3];
        theme.Dialogue.SpeakerColor = colors[2]; theme.Dialogue.BorderColor = colors[1]; theme.Dialogue.BackgroundColor = colors[0];
    }
}
