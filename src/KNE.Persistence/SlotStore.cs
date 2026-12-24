// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text;
using System.Text.Json;

namespace KNE;

public sealed record SlotSummary(string Slot, DateTime ModifiedUtc, string Preview, bool Damaged);

/// <summary>V1 storage under an already selected directory. The host chooses the profile.</summary>
public sealed class SlotStore<T> where T : class
{
    private readonly SlotCodec<T> codec;
    private readonly string projectPath;
    public string DirectoryPath { get; }

    public SlotStore(string projectPath, string directory, SlotCodec<T> codec)
    {
        this.projectPath = PathSafety.NormalizeDirectory(projectPath);
        DirectoryPath = PathSafety.NormalizeDirectory(directory);
        this.codec = codec;
    }

    private string ResetMarker => PathSafety.ResolveRelative(DirectoryPath, ".legacy-import-complete");

    public void ImportIfNeeded(string source)
    {
        if (!File.Exists(ResetMarker)) ImportLegacySlots(source);
    }

    /// <summary>Copies quick/auto slots without replacing project slots or deleting legacy files.</summary>
    public void ImportLegacySlots(string source)
    {
        foreach (string slot in new[] { "quick", "auto" })
        {
            string oldPath = PathSafety.ResolveRelative(source, slot + ".json");
            string target = SlotPath(slot);
            if (!File.Exists(oldPath) || File.Exists(target)) continue;
            Directory.CreateDirectory(DirectoryPath);
            try { File.Copy(oldPath, target, overwrite: false); }
            catch (IOException) when (File.Exists(target)) { }
        }
    }

    public string SlotPath(string slot)
    {
        PathSafety.ValidateFileName(slot);
        if (slot.Length > 80 || slot.Contains('.') || slot.Equals("preferences", StringComparison.OrdinalIgnoreCase) || slot.Equals("settings", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Имя слота: до 80 символов без точек; preferences/settings зарезервированы.", nameof(slot));
        return PathSafety.ResolveRelative(DirectoryPath, slot + ".json");
    }

    public bool Exists(string slot) => File.Exists(SlotPath(slot));

    /// <summary>Enumerates readable and damaged slots for a manual selection screen.</summary>
    public async Task<IReadOnlyList<SlotSummary>> ListAsync(CancellationToken token = default)
    {
        PathSafety.RejectLinks(DirectoryPath);
        if (!Directory.Exists(DirectoryPath)) return [];
        var entries = new List<SlotSummary>();
        foreach (string path in Directory.EnumerateFiles(DirectoryPath, "*.json"))
        {
            token.ThrowIfCancellationRequested();
            string slot = Path.GetFileNameWithoutExtension(path);
            try { _ = SlotPath(slot); } catch (ArgumentException) { continue; }
            string text;
            bool damaged = false;
            try { text = codec.Describe(await LoadAsync(slot, token).ConfigureAwait(false)).Text!; }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException) { text = "Повреждённое сохранение"; damaged = true; }
            entries.Add(new(slot, File.GetLastWriteTimeUtc(path), text.Length > 100 ? text[..100] + "…" : text, damaged));
        }
        return entries.OrderByDescending(e => e.ModifiedUtc).ThenBy(e => e.Slot, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>Deletes only the selected validated slot.</summary>
    public void Delete(string slot)
    {
        string path = SlotPath(slot);
        if (!File.Exists(path)) return;
        File.Delete(path);
        RemovePreview(path);
    }

    private static string Sidecar(string path) => path + ".kne-preview.png";
    private const int PreviewLimit = 512 * 1024;

    private static bool PreviewHeader(ReadOnlySpan<byte> data) =>
        data.Length >= 24 && data.Length <= PreviewLimit &&
        data[..24].SequenceEqual(new byte[] { 137,80,78,71,13,10,26,10, 0,0,0,13,73,72,68,82, 0,0,1,64,0,0,0,180 });

    // A missing, locked or corrupt optional image never prevents loading a
    // checkpoint. Bound both the compressed size and the dimensions before decode.
    public async Task<byte[]?> ReadPreviewAsync(string slot, CancellationToken token = default)
    {
        var path = SlotPath(slot);
        token.ThrowIfCancellationRequested();
        if (!File.Exists(path)) return null;
        try
        {
            var image = Sidecar(path);
            PathSafety.RejectLinks(image);
            await using var stream = new FileStream(image, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                4096,FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (stream.Length is < 24 or > PreviewLimit) return null;
            byte[] data = new byte[stream.Length];
            await stream.ReadExactlyAsync(data,token).ConfigureAwait(false);
            return PreviewHeader(data) ? data : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }

    // A project may already contain an unrelated file at the derived name.
    // Only replace or remove an existing image in our bounded preview format.
    private static bool IsPreview(string path)
    {
        PathSafety.RejectLinks(path);
        using var stream = File.OpenRead(path);
        if (stream.Length is < 24 or > PreviewLimit) return false;
        Span<byte> header = stackalloc byte[24];
        stream.ReadExactly(header);
        return PreviewHeader(header);
    }

    private static void RemovePreview(string slotPath)
    {
        var path = Sidecar(slotPath);
        try
        {
            if (!File.Exists(path) || !IsPreview(path)) return;
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Failure to remove a cache entry cannot undo a committed deletion.
        }
    }

    /// <summary>Deletes recognized checkpoints belonging to this project, preserving preferences and unrelated files.</summary>
    public async Task<int> DeleteAllProgressAsync(CancellationToken token = default)
    {
        PathSafety.RejectLinks(DirectoryPath);
        if (!Directory.Exists(DirectoryPath)) return 0;
        var targets = new List<string>();
        // Never recursively delete a selected directory. Check ownership and every individual path first.
        foreach (string path in Directory.EnumerateFiles(DirectoryPath, "*.json"))
        {
            token.ThrowIfCancellationRequested();
            string slot = Path.GetFileNameWithoutExtension(path);
            try
            {
                var value = codec.Describe(await LoadAsync(slot, token).ConfigureAwait(false));
                if (PathSafety.NormalizeDirectory(value.ProjectPath).Equals(projectPath, StringComparison.OrdinalIgnoreCase)) targets.Add(SlotPath(slot));
            }
            catch (Exception error) when (error is InvalidDataException or ArgumentException or IOException or JsonException) { }
        }
        token.ThrowIfCancellationRequested();
        foreach (string target in targets) { PathSafety.RejectLinks(target); File.Delete(target); RemovePreview(target); }
        if (targets.Count > 0)
            await File.WriteAllTextAsync(ResetMarker, "Progress was reset; do not restore legacy slots automatically.").ConfigureAwait(false);
        return targets.Count;
    }

    public Task SaveAsync(string slot, T checkpoint, CancellationToken token = default) =>
        SaveCoreAsync(slot,checkpoint,null,token);

    public Task SaveWithPreviewAsync(string slot, T checkpoint, byte[] png, CancellationToken token = default)
    {
        if (!PreviewHeader(png)) throw new InvalidDataException("Expected a 320×180 PNG slot preview.");
        return SaveCoreAsync(slot,checkpoint,png,token);
    }

    private async Task SaveCoreAsync(string slot, T checkpoint, byte[]? png, CancellationToken token)
    {
        // Preserve the v1 error order for invalid rollback data, slot names and size.
        codec.ValidateRollback(checkpoint);
        string target = SlotPath(slot);
        var bytes = SlotCodec<T>.EncodeValidated(checkpoint);
        Directory.CreateDirectory(DirectoryPath);
        token.ThrowIfCancellationRequested();
        // SlotPath already checked the target and its parents. The sibling name is
        // generated here. CreateNew rejects a collision without opening an existing file.
        string temporary = Path.Combine(DirectoryPath, Guid.NewGuid().ToString("N") + ".tmp");
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            bufferSize: 1, FileOptions.Asynchronous);
        string thumbnail = temporary + ".png";
        bool staged = false;
        bool committed = false;
        try
        {
            await using (stream.ConfigureAwait(false))
                await stream.WriteAsync(bytes, token).ConfigureAwait(false);
            if (png != null)
            {
                PathSafety.RejectLinks(Sidecar(target));
                await using var output = new FileStream(thumbnail,FileMode.CreateNew,FileAccess.Write,FileShare.None,
                    4096,FileOptions.Asynchronous);
                staged = true;
                await output.WriteAsync(png,token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            // The same-directory replacement is the commit point. Never truncate the
            // previous slot if writing the temporary file fails or is cancelled.
            File.Move(temporary, target, true);
            committed = true;
            // Do not observe cancellation between the JSON commit and its
            // optional image. The original slot format stays unchanged.
            if (staged)
            {
                try
                {
                    var path = Sidecar(target);
                    File.Move(thumbnail,path,File.Exists(path) && IsPreview(path));
                    staged = false;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { RemovePreview(target); }
            }
            else RemovePreview(target);
        }
        finally
        {
            if (!committed) File.Delete(temporary);
            if (staged) File.Delete(thumbnail);
        }
    }

    public async Task<T> LoadAsync(string slot, CancellationToken token = default)
    {
        string path = SlotPath(slot);
        // Inspect the opened file, not a path that could refer to a different file
        // by the time the read begins. Keep BOM detection for older text files.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (stream.Length > SlotCodec.MaximumBytes) throw new InvalidDataException("Файл сохранения слишком большой.");
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return codec.Decode(await reader.ReadToEndAsync(token).ConfigureAwait(false));
    }
}
