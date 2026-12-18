// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("KNE.Tests")]

// Both KNE.dll and the standalone Game.dll used to define this public type.
// Keep their metadata references valid for callers built before the split.
[assembly: TypeForwardedTo(typeof(KNE.PathSafety))]
