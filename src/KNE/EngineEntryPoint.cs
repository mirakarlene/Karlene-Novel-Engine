// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

internal static class EngineEntryPoint
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length is 2 or 3 or 4 && args[0] == "--lua-worker")
        {
            // Both the editor and an exported game use this executable for Lua.
            // The pipe worker does not need an Application or its WPF resources.
            WineCompatibility.ApplyOverride(args);
            Environment.ExitCode = LuaWorker.RunAsync(args[1], args.Length >= 3 ? args[2] : null,
                args.Length == 4 && args[3] == "--preview").GetAwaiter().GetResult();
            return;
        }

        App.Main();
    }
}
