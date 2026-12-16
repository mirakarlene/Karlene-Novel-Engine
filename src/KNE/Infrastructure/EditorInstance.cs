// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace KNE;

internal static class EditorInstance
{
    internal static FileStream? Enter(string settingsPath, bool allowMultiple)
    {
        string marker = Path.ChangeExtension(Path.GetFullPath(settingsPath), ".instances");
        Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
        string identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(marker.ToUpperInvariant())));
        using var admission = new Mutex(false, @"Global\KNE.Editor." + identity);
        try { if (!admission.WaitOne(TimeSpan.FromSeconds(5))) throw new IOException("Не удалось проверить запущенные окна KNE."); }
        catch (AbandonedMutexException) { }
        try
        {
            if (!File.Exists(marker))
                using (File.Open(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            if (!allowMultiple)
            {
                try { using var probe = File.Open(marker, FileMode.Open, FileAccess.Read, FileShare.None); }
                catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33) { return null; }
            }
            // Each editor holds a reader. A later single-instance launch sees
            // any surviving reader, even if the first editor already closed.
            return File.Open(marker, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        finally { admission.ReleaseMutex(); }
    }
}
