// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE;

/// <summary>A persisted editor palette option; the actual colors live in Theme.xaml.</summary>
public sealed record EditorThemeOption(string Id, string Label);

public static partial class EditorTheme
{
    internal static IReadOnlyList<EditorThemeOption> BuiltInThemes { get; } = [new("kne", "KNE · акварель"), new("light", "Светлая"), new("dark", "Тёмная"), new("rose", "Розовый кварц"), new("ocean", "Ночной океан"), new("forest", "Лесной туман"), new("amber", "Тёплый янтарь"), new("lavender", "Лавандовый рассвет"), new("midnight", "Полночь"), new("cherry", "Вишнёвый бархат"), new("sand", "Песчаный берег"), new("aurora", "Северное сияние"), new("sapphire", "Сапфировая ночь"), new("peach", "Персиковый рассвет"), new("graphite", "Графит"), new("mint", "Мятный сад"), new("plum", "Сливовый бархат")];
}
