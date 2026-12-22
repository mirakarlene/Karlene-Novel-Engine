// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

internal static class EngineEntryPoint
{
    [STAThread]
    private static void Main(string[] args)
    {
        switch (LaunchSelection.BeforeWpf(args))
        {
            case LaunchSelection.Watchdog watchdog:
                EarlyRoles.RunWatchdog(watchdog, static (id, ticks, path) => EngineLaunch.WatchAsync(id, ticks, path));
                return;
            case LaunchSelection.Worker worker:
                Environment.ExitCode = EarlyRoles.RunWorker(worker, args, WorkerComposition.RunAsync);
                return;
            case null:
                App.Main();
                return;
            default:
                throw new InvalidOperationException();
        }
    }
}
