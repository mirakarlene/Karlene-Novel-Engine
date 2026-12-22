// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.Globalization;

namespace KNE;

// These hosts run to completion on the entry thread without a dispatcher.
// The watchdog is best effort. Only the worker supplies a process exit code.
internal static class EarlyRoles
{
    internal static void RunWatchdog(LaunchSelection.Watchdog role, Func<int, long, string, Task> watch)
    {
        try
        {
            watch(int.Parse(role.Pid, CultureInfo.InvariantCulture),
                long.Parse(role.Ticks, CultureInfo.InvariantCulture), role.Journal).GetAwaiter().GetResult();
        }
        catch (Exception error) { Trace.TraceError("Engine watchdog: {0}", error); }
    }

    internal static int RunWorker(LaunchSelection.Worker role, string[] arguments,
        Func<string, string?, bool, Task<int>> start)
    {
        WineCompatibility.ApplyOverride(arguments);
        // WorkerComposition owns stdin/stdout, the debug connection and the VM.
        return start(role.Project, role.Scene, role.Preview).GetAwaiter().GetResult();
    }
}
