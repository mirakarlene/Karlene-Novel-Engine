// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).


using System.Text.Json;

namespace KNE.Player.Native;

internal static class Installation
{
    internal static readonly PlayerManifest? Manifest = ReadManifest();
    internal static string Content => Path.Combine(AppContext.BaseDirectory, "project");

    // A single-file application extracts its content to a versioned cache.
    // Keep local user data beside the original executable across updates.
    internal static string? Saves => Manifest?.SavesDirectory(
        Manifest.ReleaseMode == "single_file" ? Path.GetDirectoryName(Environment.ProcessPath!)! : AppContext.BaseDirectory);
    internal static string? UserDirectory => Saves == null ? null : Path.GetDirectoryName(Saves);

    private static PlayerManifest? ReadManifest()
    {
        using var stream = typeof(Installation).Assembly.GetManifestResourceStream("KNE.Player.json");
        if (stream == null) return null;
        var manifest = JsonSerializer.Deserialize<PlayerManifest>(stream);
        return manifest != null && Guid.TryParseExact(manifest.GameId, "N", out _) &&
            manifest.SaveLocation is "local" or "appdata" ? manifest :
            throw new InvalidDataException("Некорректный манифест сборки.");
    }
}
