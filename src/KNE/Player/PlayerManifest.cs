// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;

namespace KNE;

/// <summary>Embedded game identity; build-machine paths and credentials are never shipped.</summary>
public sealed record PlayerManifest(string GameId, string Title, string SaveLocation, string ReleaseMode, string Author, string Team, string Version, string ContentRevision = "", bool TestBuild = false)
{
    public string SavesDirectory(string executableDirectory, string? appData = null) => Path.Combine(SaveLocation == "local" ? executableDirectory : Path.Combine(appData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KNE", "games", GameId), "saves");
}
