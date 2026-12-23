// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Text.Json;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe partial class SceneProbe
{
    // Use the same observer and clock as the recorded Cmotion path, but
    // retain the round trip through the worker and the independent preview.
    private sealed class LiveObserver : IDisposable
    {
        private readonly Process process;
        private readonly string folder;

        public LiveObserver(RecoveryWindow player, string path, string folder)
        {
            this.folder = folder;
            process = StartObserver(player.Handle, path, folder);
            try { Settle(); }
            catch { Dispose(); throw; }
        }

        private static void Settle()
        {
            long until = Now() + 7_500_000;
            do { Pump(); Thread.Sleep(10); } while (Now() < until);
        }

        public double Finish(long request, long received, long prepared, long returned)
        {
            Settle();
            File.WriteAllText(Path.Combine(folder, "observer.stop"), "");
            if (!process.WaitForExit(5000) || process.ExitCode != 0) throw new IOException("Live WGC failure");

            // Present may return after composition, especially when a
            // diagnostic readback is enabled. Reject changes before drawing.
            string? before = null;
            long previous = 0, visible = 0;
            foreach (string line in File.ReadLines(Path.Combine(folder, "display.csv")).Skip(1))
            {
                var fields = line.Split(',');
                long at = long.Parse(fields[0]);
                CheckProbe(at > previous, "Non-monotone WGC capture");
                previous = at;
                if (at < request) before = fields[1];
                else if (fields[1] != before && visible == 0) visible = at;
            }
            CheckProbe(before != null && visible >= prepared, "Missing live change or unstable baseline");
            File.WriteAllText(Path.Combine(folder, "live.json"), JsonSerializer.Serialize(new
            {
                replyMs = (received - request) / 10000d,
                acceptAndPreviewMs = (prepared - received) / 10000d,
                paintMs = (returned - prepared) / 10000d,
                visibleMs = (visible - request) / 10000d
            }));
            return (visible-request)/10000d;
        }

        public void Dispose()
        {
            if (!process.HasExited) { process.Kill(); process.WaitForExit(); }
            process.Dispose();
        }
    }
}
