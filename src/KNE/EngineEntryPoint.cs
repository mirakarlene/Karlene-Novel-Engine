// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.Globalization;

namespace KNE;

internal static class EngineEntryPoint
{
    [STAThread]
    private static void Main(string[] args)
    {
        var role = LaunchSelection.BeforeWpf(args);
        if (role is LaunchSelection.Watchdog(var pid, var ticks, var journal))
        {
            // Monitoring a native exit requires no dispatcher or WPF resources.
            try { EngineLaunch.WatchAsync(int.Parse(pid, CultureInfo.InvariantCulture), long.Parse(ticks, CultureInfo.InvariantCulture), journal).GetAwaiter().GetResult(); }
            catch (Exception error) { Trace.TraceError("Engine watchdog: {0}", error); }
            return;
        }
        if (role is LaunchSelection.Worker worker)
        {
            // Both the editor and an exported game use this executable for Lua.
            // The pipe worker does not need an Application or its WPF resources.
            WineCompatibility.ApplyOverride(args);
            Environment.ExitCode = WorkerComposition.RunAsync(worker.Project, worker.Scene, worker.Preview).GetAwaiter().GetResult();
            return;
        }

        App.Main();
    }
}
