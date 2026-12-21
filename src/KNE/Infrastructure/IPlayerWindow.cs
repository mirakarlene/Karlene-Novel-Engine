// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

// Commands for a player in the same WPF application. An external playtest
// instead receives commands over stdin and can replace its window on restart.
internal interface IPlayerWindow
{
    string ProjectPath { get; }
    bool IsVisible { get; }
    void ClearResourceCache();
    void ReloadPerformanceSettings();
    Task CloseForProjectDeletionAsync();
}
