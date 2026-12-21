// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace KNE;

// The embedded resources belong to KNE.dll or Game.dll even when the process
// is a renamed apphost, dotnet or a test runner. Never infer them from App.
internal static class HostBinary
{
    internal static Assembly Assembly => typeof(HostBinary).Assembly;

    internal static ProcessStartInfo StartInfo(IReadOnlyList<string> arguments)
    {
#if KNE_PLAYER
        return PlayerStartInfo(Environment.ProcessPath, AppContext.BaseDirectory, arguments);
#else
        return ManagedStartInfo(Assembly.Location, arguments);
#endif
    }

    internal static ProcessStartInfo PlayerStartInfo(string? processPath, string directory, IReadOnlyList<string> arguments)
    {
        // A system dotnet host needs the managed entry point. A bundled EXE
        // (even one named dotnet.exe) must relaunch itself, including single-file
        // builds where Assembly.Location is empty.
        if (processPath == null ||
            (Path.GetFileNameWithoutExtension(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(Path.GetDirectoryName(processPath), Path.TrimEndingDirectorySeparator(directory), StringComparison.OrdinalIgnoreCase)))
            return ManagedStartInfo(Assembly.Location, arguments);

        return NativeStartInfo(processPath, directory, arguments);
    }

    internal static ProcessStartInfo ManagedStartInfo(string assembly, IReadOnlyList<string> arguments)
    {
        if (string.IsNullOrEmpty(assembly))
            return NativeStartInfo(Environment.ProcessPath ?? throw new IOException("Не найден исполняемый файл игры."),
                AppContext.BaseDirectory, arguments);
        string executable = Path.ChangeExtension(assembly, ".exe");
        if (File.Exists(executable)) return NativeStartInfo(executable, Path.GetDirectoryName(assembly)!, arguments);
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == Path.GetFileNameWithoutExtension(assembly))
            return NativeStartInfo(Environment.ProcessPath!, AppContext.BaseDirectory, arguments);

        var info = NativeStartInfo("dotnet", Path.GetDirectoryName(assembly)!, arguments);
        info.ArgumentList.Insert(0, assembly);
        return info;
    }

    private static ProcessStartInfo NativeStartInfo(string executable, string directory, IReadOnlyList<string> arguments)
    {
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, WorkingDirectory = directory,
            CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden
        };
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        return info;
    }
}
