// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;

namespace KNE;

internal static class ProjectLifecycle
{
    internal const double DefaultSplashSeconds = 2;
    internal const double DefaultIdleSeconds = 60;

    internal static string? Script(EntryPoints? entries, string kind) => kind switch
    {
        "menu" => entries?.MenuScript,
        "idle" => entries?.IdleScript,
        "save" => entries?.SaveScript,
        "exit" => entries?.ExitScript,
        "error" => entries?.ErrorScript,
        _ => throw new ArgumentException("Неизвестное событие проекта: " + kind)
    };

    internal static string? Resolve(ProjectInfo project, string? path) =>
        string.IsNullOrWhiteSpace(path) ? null : PathSafety.ResolveRelative(project.Path, path);

    internal static IEnumerable<string> Paths(EntryPoints? entries)
    {
        if (entries == null) yield break;
        foreach (string? path in new[] { entries.PreMenuScene, entries.SplashImage, entries.IdleScript, entries.SaveScript,
                     entries.ExitScript, entries.MenuScript, entries.ErrorScript })
            if (!string.IsNullOrWhiteSpace(path)) yield return path;
    }

    // The WPF splash screen also accepts icons and TIFF, unlike scene textures.
    internal static IReadOnlyList<string> SplashExtensions { get; } =
        [.. ResourcePaths.ImageExtensions, ".ico", ".tif", ".tiff"];

    internal static bool SupportsImage(string path) => SplashExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    internal static double Duration(double? value, double fallback, double maximum)
    {
        if (value is not double seconds) return fallback;
        if (!double.IsFinite(seconds) || seconds <= 0 || seconds > maximum)
            throw new InvalidDataException($"Укажите время больше нуля и до {maximum} секунд.");
        return seconds;
    }
}

internal sealed record ProjectLifecycleEvent(string Kind, string? Value = null);
