// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace KNE;

// One owner per open document. A graph may serialize differently from the input
// JSON, so the dirty baseline and the identity of the bytes on disk are separate.
internal sealed class ProjectDocumentFile(string root, string path, string initial, byte[]? fingerprint,
    int limit, string sizeError, string conflictError, Encoding? encoding = null)
{
    internal sealed record Revision(long Number, string Content);
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly Encoding[] Marked = [new UTF32Encoding(false,true,true), new UTF32Encoding(true,true,true),
        new UnicodeEncoding(false,true,true), new UnicodeEncoding(true,true,true), new UTF8Encoding(true,true)];
    private byte[]? disk = fingerprint;
    private long next;
    private int writing;
    internal Revision Saved { get; private set; } = new(0, initial);

    // Independent tabs may refer to the same file. Serialize the final check
    // and replacement without retaining a permanent dictionary of project paths.
    private static readonly SemaphoreSlim[] Commits = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    internal static async Task<(string Text, byte[] Fingerprint)> ReadAsync(string path, int limit,
        string sizeError, CancellationToken token)
    {
        var source = await ReadSourceAsync(path,limit,sizeError,token,strict:false);
        return (source.Text,source.Fingerprint);
    }

    internal static async Task<(string Text, byte[] Fingerprint, Encoding Encoding)> ReadSourceAsync(
        string path,int limit,string sizeError,CancellationToken token,bool strict=true)
    {
        await using var stream = OpenRead(path);
        if (stream.Length > limit) throw new InvalidDataException(sizeError);
        byte[] bytes = new byte[(int)stream.Length];
        await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        // Layouts and graph JSON keep their original StreamReader behavior.
        if (!strict)
        {
            using var reader=new StreamReader(new MemoryStream(bytes),Encoding.UTF8,true);
            return (reader.ReadToEnd(),SHA256.HashData(bytes),reader.CurrentEncoding);
        }
        // Keep the existing BOM detection for Lua and KRL. A BOM-only change
        // must still count as an external edit when we next replace the file.
        // UTF-32 LE shares the first two bytes of the UTF-16 LE marker.
        // Match it first and reject malformed sequences before any rewrite.
        foreach (var codec in Marked)
            if (bytes.AsSpan().StartsWith(codec.Preamble))
                return (codec.GetString(bytes,codec.Preamble.Length,bytes.Length-codec.Preamble.Length),
                    SHA256.HashData(bytes),codec);
        return (Utf8.GetString(bytes),SHA256.HashData(bytes),Utf8);
    }

    private static FileStream OpenRead(string path) => new(path, FileMode.Open, FileAccess.Read,
        FileShare.Read | FileShare.Delete, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);

    internal async Task CheckCurrentAsync(CancellationToken token)
    {
        using var current = await VerifyAsync(token);
    }

    private async Task<FileStream?> VerifyAsync(CancellationToken token)
    {
        PathSafety.EnsureInside(root, path);
        if (disk == null)
        {
            if (File.Exists(path) || Directory.Exists(path)) throw new IOException(conflictError);
            return null;
        }
        if (!File.Exists(path)) throw new IOException(conflictError);
        var current = OpenRead(path);
        try
        {
            if (current.Length > limit) throw new IOException(conflictError);
            var actual = await SHA256.HashDataAsync(current, token).ConfigureAwait(false);
            if (!disk.SequenceEqual(actual)) throw new IOException(conflictError);
            return current;
        }
        catch
        {
            current.Dispose();
            throw;
        }
    }

    internal async Task SaveAsync(string content, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref writing, 1) != 0)
            throw new InvalidOperationException("Сохранение ещё не завершено.");
        try
        {
            // Capture before the first await. The live document can change during
            // staging. Only the revision actually committed becomes the baseline.
            var revision = new Revision(++next, content);
            var codec = encoding ?? Utf8;
            int length=codec.GetByteCount(content);
            if ((long)length + codec.Preamble.Length > limit) throw new InvalidDataException(sizeError);
            PathSafety.EnsureInside(root, path);
            if (disk == null) Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            byte[] bytes = new byte[codec.Preamble.Length+length];
            codec.Preamble.CopyTo(bytes);
            codec.GetBytes(revision.Content,bytes.AsSpan(codec.Preamble.Length));
            disk = await CommitAsync(bytes, token);
            Saved = revision;
        }
        finally { Volatile.Write(ref writing, 0); }
    }

    private async Task<byte[]> CommitAsync(byte[] bytes, CancellationToken token)
    {
        string temporary = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.tmp");
        bool staged = false;
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                             FileShare.None, 4096, FileOptions.Asynchronous))
            {
                staged = true;
                // Small or empty writes may finish synchronously. Hand control
                // back to the owner before allowing the commit to start.
                await Task.Yield();
                await stream.WriteAsync(bytes, token).ConfigureAwait(false);
            }

            var hash = SHA256.HashData(bytes);
            var gate = Commits[(uint)StringComparer.OrdinalIgnoreCase.GetHashCode(path) % Commits.Length];
            await gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                // Keep the target closed to in-place writers until replacement.
                // Create and replace have different preconditions even in a race.
                using var current = await VerifyAsync(token).ConfigureAwait(false);
                PathSafety.EnsureInside(root, temporary);
                PathSafety.EnsureInside(root, path);
                token.ThrowIfCancellationRequested();
                if (current == null) File.Move(temporary, path);
                else File.Replace(temporary, path, null);
                staged = false;
                return hash;
            }
            finally { gate.Release(); }
        }
        finally
        {
            if (staged) File.Delete(PathSafety.EnsureInside(root, temporary));
        }
    }
}
