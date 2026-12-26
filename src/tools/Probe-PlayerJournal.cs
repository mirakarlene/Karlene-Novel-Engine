#:property PublishAot=false
// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using System.Text.Json;

if (args is not [string dll]) throw new ArgumentException("Expected path to KNE.dll");
var diagnostics = Assembly.LoadFrom(Path.GetFullPath(dll)).GetType("KNE.EngineDiagnostics", true)!;
var folder = Directory.CreateTempSubdirectory("kne-journal-");
try
{
    // Use the writer from the tested build, without changing its code or
    // opening a project. No game, worker or audio device runs in this probe.
    var path = Path.Combine(folder.FullName, "session.json");
    const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
    var writer = Activator.CreateInstance(diagnostics, flags, null, [path, Environment.ProcessId, 1L, false, null], null)!;
    var record = diagnostics.GetMethod("Record", flags)!;
    var error = diagnostics.GetProperty("PersistenceError", flags)!;
    var snapshot = diagnostics.GetProperty("Snapshot", flags)!;
    Console.WriteLine("step,inMemory,onDisk,persistenceError");
    Sample("initial");
    using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
    {
        record.Invoke(writer, ["probe", "last-event"]);
        Sample("during-read");
    }
    // A subsequent write can mask a lost final update. Check both sides
    // of that boundary and distinguish the journal from in-memory state.
    Sample("after-read");
    record.Invoke(writer, ["probe", "next-event"]);
    Sample("after-next-event");

    void Sample(string label)
    {
        using var disk = JsonDocument.Parse(File.ReadAllBytes(path));
        var memory = JsonSerializer.SerializeToElement(snapshot.GetValue(writer));
        Console.WriteLine($"{label},{memory.GetProperty("Trace").GetArrayLength()}," +
            $"{disk.RootElement.GetProperty("Trace").GetArrayLength()},{error.GetValue(writer) != null}");
    }
}
finally
{
    File.Delete(Path.Combine(folder.FullName, "session.json"));
    File.Delete(Path.Combine(folder.FullName, "session.json.tmp"));
    folder.Delete();
}
