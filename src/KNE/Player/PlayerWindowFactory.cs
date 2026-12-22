// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

// Immutable factories may survive a playtest restart. Sessions, presentation
// generations and SDK registrations are independent for every new window.
internal sealed class PlayerWindowFactory
{
    internal Func<PlayerSessions> Sessions { get; init; } = () => PlayerComposition.CreateSessions();
    internal Func<RuntimePresenter> Presenter { get; init; } = () => new();
    internal Func<ProjectInfo, GameWindow, PluginHost> Plugins { get; init; } =
        (project, window) => new(project.Path, false, window, project.PluginSandboxMode,
            project.DisabledApplicationPlugins, project.Engine.Security);
    internal string? PresentationMode { get; init; } = Environment.GetEnvironmentVariable("KNE_PLAYER_PRESENTATION");

    internal ValueTask<GameWindow> CreateAsync(ProjectInfo project, GameSaveStore? saves = null,
        bool preview = false, bool deferBackground = true, bool countLaunch = true) =>
        GameWindow.CreateOwnedAsync(Sessions(), sessions =>
            new GameWindow(project, saves, preview, deferBackground, sessions, this) { CountSystemLaunch = countLaunch });
}
