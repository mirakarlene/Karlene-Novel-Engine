// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace KNE;

internal static class SingleFileSaves
{
    internal static async Task ImportAsync(PlayerManifest game, ProjectInfo project, string extracted,
        string installed, CancellationToken token)
    {
        if (game.ReleaseMode != "single_file") return;
        try
        {
            // Never scan sibling bundles. Only this process's extraction root
            // is known to belong to the currently running executable.
            var local = game with { SaveLocation = "local" };
            string source = local.SavesDirectory(extracted);
            string target = local.SavesDirectory(installed);
            if (!Directory.Exists(source) || PathSafety.NormalizeDirectory(source).Equals(
                    PathSafety.NormalizeDirectory(target), StringComparison.OrdinalIgnoreCase)) return;
            PathSafety.RejectLinks(source);
            string marker = PathSafety.ResolveRelative(target, ".kne-bundle-import-" + game.GameId);
            if (File.Exists(marker) || File.Exists(PathSafety.ResolveRelative(target, ".legacy-import-complete"))) return;

            // Persistent location is independent of slot location. Never
            // import profile data or overwrite a newer launch counter.
            bool localSlots = game.SaveLocation == "local";
            string location = project.Engine.Performance.PersistentLocation;
            if (location == "local" || (location == "saves" && localSlots))
            {
                try
                {
                    if (File.Exists(PathSafety.ResolveRelative(source, "persistent")) &&
                        !File.Exists(PathSafety.ResolveRelative(target, "persistent")))
                    {
                        _ = new PersistentGameStore(source).LaunchCount; // Validate before copying.
                        await PersistentGameStore.CopyIfMissingAsync(source, target).ConfigureAwait(false);
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                    InvalidDataException or JsonException or ArgumentException)
                {
                    // A broken counter must not prevent recovery of independent slots.
                    Trace.WriteLine(error);
                }
            }
            if (!localSlots) return;

            var legacy = new SlotStore<GameCheckpoint>(project.Path, source, GameSaveStore.Codec);
            var current = new SlotStore<GameCheckpoint>(project.Path, target, GameSaveStore.Codec);
            bool complete = true;
            foreach (string file in Directory.EnumerateFiles(source, "*.json", SearchOption.TopDirectoryOnly))
            {
                token.ThrowIfCancellationRequested();
                string slot = Path.GetFileNameWithoutExtension(file);
                try
                {
                    string destination = current.SlotPath(slot);
                    if (File.Exists(destination)) continue;
                    // Keep the validated source locked until publication. Copy
                    // the original bytes so v1 extensions and timestamps survive.
                    using var guard = File.OpenRead(legacy.SlotPath(slot));
                    var point = await legacy.LoadAsync(slot, token).ConfigureAwait(false);
                    if (!string.Equals(point.ProjectPath, "kne-game:" + game.GameId, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!CopyMissing(file, destination)) continue;
                    if (await legacy.ReadPreviewAsync(slot, token).ConfigureAwait(false) is { } preview)
                    {
                        var image = destination + ".kne-preview.png";
                        PathSafety.RejectLinks(image);
                        if (!File.Exists(image))
                        {
                            using var output = new FileStream(image, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                            output.Write(preview);
                        }
                    }
                }
                catch (Exception error) when (error is ArgumentException or InvalidDataException or JsonException)
                {
                    // Reserved names, unrelated JSON and broken slots stay in the old cache.
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    complete = false;
                    Trace.WriteLine(error);
                }
            }
            // After a successful pass a deliberately deleted slot must stay
            // deleted. A failed or interrupted pass can safely be retried.
            if (complete)
            {
                token.ThrowIfCancellationRequested();
                Directory.CreateDirectory(target);
                using var done = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            // A locked cache or read-only installation must not preempt the
            // normal storage diagnostics and configured fallback of the shell.
            Trace.WriteLine(error);
        }
    }

    private static bool CopyMissing(string source, string destination)
    {
        PathSafety.RejectLinks(source);
        PathSafety.RejectLinks(destination);
        if (File.Exists(destination)) return false;
        string folder = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(folder);
        string temporary = PathSafety.ResolveRelative(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.Copy(source, temporary);
            File.Move(temporary, destination, overwrite: false);
            return true;
        }
        catch (IOException) when (File.Exists(destination)) { return false; }
        finally { File.Delete(temporary); }
    }
}
