// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

// These decisions only inspect argv. Keep parsing (including failures) and
// changes to the process environment in the handlers that own them.
internal static class LaunchSelection
{
    internal const string PlayProjectSwitch = "--play-project";
    internal enum Build { Editor, Player }

    internal abstract record EarlyRole;
    internal sealed record Watchdog(string Pid, string Ticks, string Journal) : EarlyRole;
    internal sealed record Worker(string Project, string? Scene, bool Preview) : EarlyRole;

    // Null continues to App.Main. A third argument is always a scene, even
    // "--preview". An unknown fourth argument still selects the worker.
    internal static EarlyRole? BeforeWpf(string[] args) => args switch
    {
        ["--engine-watchdog", var pid, var ticks, var journal] => new Watchdog(pid, ticks, journal),
        ["--lua-worker", var project] => new Worker(project, null, false),
        ["--lua-worker", var project, var scene] => new Worker(project, scene, false),
        ["--lua-worker", var project, var scene, var flag] => new Worker(project, scene, flag == "--preview"),
        _ => null
    };

    internal abstract record Service;
    internal sealed record Recovery(string Journal) : Service;
    internal sealed record Syntax : Service;
    internal sealed record GameConsole(string Pipe, string Shortcut) : Service;

    // WPF supplies its own arguments. Flags also count towards the exact
    // command length and may occupy a positional slot, so never strip them.
    internal static bool DisablePlugins(string[] args) => args.Contains("--disable-plugins", StringComparer.Ordinal);

    internal static Service? WpfService(string[] args) => args switch
    {
        ["--engine-recovery", var journal] => new Recovery(journal),
        ["--analyze-syntax"] => new Syntax(),
        ["--game-console", var pipe, var shortcut] => new GameConsole(pipe, shortcut),
        _ => null
    };

    // Game checks this after loading its manifest, before starting diagnostics.
    internal static bool VerifyPlayer(string[] args, Build build) =>
        build == Build.Player && args.Contains("--verify-player", StringComparer.Ordinal);

    internal abstract record WindowRole;
    internal sealed record Game(bool CountSystemLaunch) : WindowRole;
    internal sealed record Playtest(string Project, string WorkArea) : WindowRole;
    internal sealed record Editor : WindowRole;

    // Only the normal startup path reaches this decision, after the Startup event.
    internal static WindowRole ForWindow(string[] args, Build build)
    {
        if (build == Build.Player)
            return new Game(!args.Contains("--system-restart", StringComparer.Ordinal));
        // Keep the three positional arguments intact, even when a path looks like a switch.
        // Only the reserved suffix belongs to the player. Its parser reports invalid options.
        return args is [PlayProjectSwitch, var project, var area, ..] && args.Skip(3).All(ShellOptions.IsOption)
            ? new Playtest(project, area) : new Editor();
    }
}
