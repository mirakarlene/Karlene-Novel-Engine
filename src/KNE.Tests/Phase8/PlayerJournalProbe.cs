// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace KNE.Tests.Phase8;

internal static class PlayerJournalProbe
{
    // A reader can temporarily block replacement of the journal on Windows.
    // Ask only the failed test's child to exit so Complete can flush the in-memory
    // history once more. Never reissue input or turn a timeout into a pass.
    internal static async Task<string> OnTimeout(Process child, string? path, string expected, int count = 1)
    {
        var deadline = DateTimeOffset.UtcNow;
        try
        {
            if (path == null || child.HasExited || !child.CloseMainWindow()) return "No final journal";
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            var final = EngineDiagnostics.Read(path);
            if (final.ProcessId != child.Id || !final.CleanExit) return "No clean exit";
            var matches = final.Trace.Where(e => e.Operation == expected ||
                e.Detail.Contains(expected, StringComparison.Ordinal)).ToArray();
            if (matches.Length < count) return $"Final journal found {matches.Length}/{count} events";
            var age = (deadline - matches[count - 1].Time).TotalMilliseconds;
            return FormattableString.Invariant($"Final journal event #{count} relative to timeout: {-age:F0} ms");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
            or InvalidOperationException or InvalidDataException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            // Leave forced cleanup to the existing finally block and preserve the original error.
            return "Final journal unavailable: " + error.GetType().Name;
        }
    }
}
