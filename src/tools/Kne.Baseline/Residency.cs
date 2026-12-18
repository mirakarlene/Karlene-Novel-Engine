// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#:property PublishAot=false
#:property AllowUnsafeBlocks=true
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

// Independent check on a completed Pair.ps1 series. Only inspect the page
// metadata of the Cmotion child we start. Never read or save page contents.
if (args.Length != 2 || !OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64 ||
    Environment.SystemPageSize != 4096)
    throw new ArgumentException("Expected Windows x64, pair directory and new output directory.");
var pair = Path.GetFullPath(args[0]);
var output = Path.GetFullPath(args[1]);
if (Directory.Exists(output)) throw new IOException(output);
Directory.CreateDirectory(output);
using var machine = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(pair, "machine.json")));
using var report = new StreamWriter(Path.Combine(output, "resident.tsv")) { AutoFlush = true };
report.WriteLine("side\tround\tseconds\tkind\tpages");
for (int round = 1; round <= 3; round++)
foreach (string side in round == 2 ? new[] { "after", "before" } : new[] { "before", "after" })
{
    string dir = Path.Combine(output, $"{side}-{round}");
    string game = Path.Combine(dir, "game");
    string source = Path.Combine(pair, side, $"main-{round}", "players", "Cmotion", "release-framework_dependent", "game");
    foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
    {
        string target = Path.Combine(game, Path.GetRelativePath(source, file));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(file, target);
    }
    string driver = machine.RootElement.GetProperty("builds").GetProperty(side).GetProperty("driver").GetString()!;
    var start = new ProcessStartInfo(Path.Combine(game, "Cmotion.exe")) { WorkingDirectory = game, UseShellExecute = false };
    start.Environment["DOTNET_STARTUP_HOOKS"] = Path.ChangeExtension(Path.Combine(pair, side, "tree", "src", driver), "dll");
    start.Environment["KNE_PROBE"] = dir;
    start.Environment["KNE_PROBE_PROJECT"] = Path.Combine(game, "project");
    start.Environment["KNE_PROBE_ROLE"] = "export";
    start.Environment["KNE_PROBE_ID"] = "Cmotion";
    start.Environment["KNE_PROBE_SECONDS"] = "30";
    using var player = Process.Start(start)!;
    try
    {
        // Keep the normal 30 s idle and motion windows, sample away from
        // transitions. This series must not enter the timing comparison.
        string marks = Path.Combine(dir, $"export-{player.Id}-marks.csv");
        var timeout = Stopwatch.StartNew();
        while (!File.Exists(marks) || !File.ReadLines(marks).Any(l => l.StartsWith("idleStart,")))
        {
            if (player.HasExited || timeout.Elapsed.TotalSeconds > 45) throw new TimeoutException(dir);
            Thread.Sleep(50);
        }
        var timer = Stopwatch.StartNew();
        foreach (int seconds in new[] { 1, 10, 28, 55 })
        {
            var remaining = TimeSpan.FromSeconds(seconds) - timer.Elapsed;
            if (remaining <= TimeSpan.Zero) throw new TimeoutException("Missed sampling window");
            Thread.Sleep(remaining);
            foreach (var (key, count) in Resident.Pages(player.SafeHandle).OrderBy(p => p.Key, StringComparer.Ordinal))
                report.WriteLine($"{side}\t{round}\t{seconds}\t{key}\t{count}");
        }
        if (!player.WaitForExit(60000) || player.ExitCode != 0 || !File.Exists(Path.Combine(dir, "done")))
            throw new InvalidDataException(dir);
        Console.WriteLine($"{side}-{round} completed");
    }
    finally { if (!player.HasExited) player.Kill(true); }
}

static unsafe partial class Resident
{
    // Windows SDK 10.0.26100.0, MEMORY_BASIC_INFORMATION64 and
    // PSAPI_WORKING_SET_BLOCK. Numbers refer to mapping type, not ownership.
    [StructLayout(LayoutKind.Sequential)]
    internal struct Region
    {
        internal ulong Start, AllocationBase;
        internal uint AllocationProtect, Padding;
        internal ulong Size;
        internal uint State, Protect, Type, Reserved;
    }
    [LibraryImport("kernel32.dll", EntryPoint = "K32QueryWorkingSet", SetLastError = true)]
    private static partial int QueryWorkingSet(SafeProcessHandle process, ulong* buffer, uint size);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nuint VirtualQueryEx(SafeProcessHandle process, ulong address, out Region region, nuint bytes);

    internal static Dictionary<string, int> Pages(SafeProcessHandle process)
    {
        var entries = new ulong[1024 * 1024];
        fixed (ulong* ptr = entries)
            if (QueryWorkingSet(process, ptr, (uint)(entries.Length * sizeof(ulong))) == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error());
        int count = checked((int)entries[0]);
        // Low 12 bits contain flags. Sort virtual pages so each contiguous
        // region needs only one lookup. Mappings may change after the snapshot.
        Array.Sort(entries, 1, count);
        var counts = new Dictionary<string, int>();
        ulong end = 0;
        string key = "unknown";
        for (int i = 1; i <= count; i++)
        {
            ulong address = entries[i] & ~4095UL;
            if (address >= end)
            {
                if (VirtualQueryEx(process, address, out Region r, (nuint)sizeof(Region)) == 0)
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                end = r.Start + r.Size;
                key = r.Type switch { 0x1000000 => "image", 0x40000 => "mapped",
                    0x20000 when (r.Protect & 0xF0) != 0 => "private-executable", 0x20000 => "private", _ => "unknown" };
            }
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }
        return counts;
    }
}
