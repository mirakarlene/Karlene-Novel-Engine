// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Kne.DependencyMap;

if (args is ["--package", var package, var reportFile])
{
    PackageMap.Write(package, reportFile);
    return;
}
if (args is ["--self-test"])
{
    Verification.CheckCycles();
    return;
}
if (args is not ([_] or [_, "--verify"]) || !File.Exists("KNE.slnx"))
    throw new ArgumentException("Run from src: dotnet run --project tools/Kne.DependencyMap -- <new output folder> [--verify]");
string output = Path.GetFullPath(args[0]);
if (Directory.Exists(output)) throw new IOException("Use a new report directory.");
var scratch = Directory.CreateTempSubdirectory("kne-architecture-");
Console.WriteLine($"Temporary build: {scratch.FullName}");
try
{
    var report = new Report();
    Build.Capture(Path.GetFullPath(".."), scratch.FullName, report);
    Directory.CreateDirectory(output);
    report.Write(output);
    if (args.Length == 2) Verification.CheckBaseline(output);
}
finally
{
    // The tool owns only its unique temporary checkout. Keep the report outside the build tree.
    scratch.Delete(recursive: true);
}
