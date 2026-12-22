// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.IO;

namespace KNE;

// These services still enter through WPF. The caller owns ShutdownMode, the
// recovery window and process termination. Each helper owns its own channel.
internal static class ServiceRoles
{
    internal static (EngineFailureReport Report, string Path) ReadRecovery(LaunchSelection.Recovery role,
        Func<string, EngineJournal> read, Func<string, EngineFailureReport> unexpected)
    {
        var journal = read(role.Journal);
        var report = journal.Failure ?? unexpected(role.Journal);
        return (report, Path.ChangeExtension(role.Journal, ".txt"));
    }

    // Keep the syntax protocol off the dispatcher and wait for EOF before exit.
    internal static int RunSyntax(Func<Task<int>> start) => Task.Run(start).GetAwaiter().GetResult();

    internal static async Task<int> RunConsoleAsync(LaunchSelection.GameConsole role, Func<string, string, Task<int>> start)
    {
        try { return await start(role.Pipe, GameConsoleShortcut.Normalize(role.Shortcut)); }
        catch (Exception error) { Trace.TraceError("Game console: {0}", error); return 1; }
    }
}
