// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

// WorkArea uses the editor's existing invariant string on the wire. Only the
// selected adapter translates it into coordinates for its windowing system.
internal sealed record PlayerLaunch(ProjectInfo Project, string? WorkArea = null,
    GameSaveStore? Saves = null, bool CountSystemLaunch = true, bool DeferBackground = true,
    ShellOptions Preferences = default);

internal interface IPlayerHostFactory
{
    ValueTask<IPlayerHost> CreateHostAsync(PlayerLaunch launch);
#if KNE_PLAYER
    PlayerSessions CreateSessions();
#endif
}

// One host spans replacements. ShowAsync signals readiness, while WhenReleased
// completes only after all outgoing owners have released their sessions.
// CloseAsync must also work before the first frame and unblock ShowAsync.
internal interface IPlayerHost
{
    Task ShowAsync(CancellationToken token);
    Task WhenReleased { get; }
    Task CloseAsync();
    void ReloadPerformanceSettings();
    void ClearResourceCache();
}
