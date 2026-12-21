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
    internal static (EngineFailureReport Report, string Path) ReadRecovery(LaunchSelection.Recovery role)
    {
        var journal = EngineDiagnostics.Read(role.Journal);
        var report = journal.Failure ?? EngineDiagnostics.RecordUnexpectedExit(role.Journal, -1)!;
        return (report, Path.ChangeExtension(role.Journal, ".txt"));
    }

    // Keep the syntax protocol off the dispatcher and wait for EOF before exit.
    internal static int RunSyntax() => Task.Run(SyntaxCheckWorker.RunAsync).GetAwaiter().GetResult();

    internal static async Task<int> RunConsoleAsync(LaunchSelection.GameConsole role)
    {
        try { return await GameTerminal.RunHelperAsync(role.Pipe, GameConsoleShortcut.Normalize(role.Shortcut)); }
        catch (Exception error) { Trace.TraceError("Game console: {0}", error); return 1; }
    }
}
