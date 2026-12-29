// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE;

/// <summary>A category in the visual command library.</summary>
public sealed record BlockGroup(string Id, string Title, string Color, string Icon = "");

public static partial class BlockLibrary
{
    /// <summary>Groups in the author-facing order.</summary>
    internal static IReadOnlyList<BlockGroup> BuiltInGroups { get; } = [
        new("terminals", "Начало и конец", "#64748B"), new("narrative", "Нарратив", "#C65C16"),
        new("logic", "Логика", "#2563A6"), new("visual", "Визуал", "#8246B3"),
        new("audio", "Звук", "#228052"), new("flows", "Потоки", "#C44A88"), new("calculations", "Вычисления", "#83CFF0"), new("async", "Асинхронность", "#BA3846"), new("triggers", "Триггеры", "#8B5A35"),
        new("configurations", "Конфигурации", "#137C83"), new("meta_system", "Мета и система", "#E3B52D"), new("shaders", "Шейдеры", "#AF5CFF"), new("plugins", "Плагины", "#6B7280")];

}
