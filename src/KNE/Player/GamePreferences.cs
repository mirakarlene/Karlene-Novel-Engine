// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

public sealed class GamePreferences
{
    public bool Animate { get; set; } = true;
    public bool? Fullscreen { get; set; }
    public double MusicVolume { get; set; } = 0.8;
    public double SoundVolume { get; set; } = 0.8;
    public int TextSpeed { get; set; } = CommandDefaults.DialogueSpeed;
    public string? Language { get; set; }
    public HashSet<string> ReadLines { get; set; } = new(StringComparer.Ordinal);
}
