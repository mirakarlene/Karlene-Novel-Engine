// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace KNE;

/// <summary>Embedded compiled graph artifacts. Managed bindings and Lua environments are rebuilt per session.</summary>
internal static class SceneCompilationCache
{
    internal const string ResourceName = "KNE.SceneCache.bin";
    private const int Version = 1;
    private const int ArtifactLimit = 8 * 1024 * 1024;
    private const int ContainerLimit = 64 * 1024 * 1024;
    private const int EntryLimit = 4096;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly Lazy<Dictionary<string, Entry>?> PackagedIndex = new(() =>
    {
        using var stream = OpenResource();
        return stream == null ? null : ReadIndex(stream);
    });

    private sealed record Entry(byte[] SourceHash, byte[] PayloadHash, long Offset, int Size);

    internal static bool Write(string root, string destination, byte[]? encryptionKey, CancellationToken token)
    {
        using var stream = File.Create(destination);
        using var writer = new BinaryWriter(stream, Utf8);
        writer.Write(Version);
        int count = 0;
        foreach (string file in ProjectLoader.EnumerateFiles(root, token).Files.Where(ScriptDocument.IsVisualPath))
        {
            token.ThrowIfCancellationRequested();
            if (count == EntryLimit) break;
            string source;
            byte[] generated;
            try
            {
                source = ScriptProtection.ReadText(file);
                generated = Utf8.GetBytes(VisualScript.Parse(source).Compile());
            }
            // The player can report invalid or oversized drafts through its normal path.
            catch (Exception error) when (error is InvalidDataException or DecoderFallbackException) { continue; }
            if (generated.Length > ArtifactLimit) continue;
            byte[] payload = encryptionKey == null ? generated : ScriptProtection.Encrypt(generated, encryptionKey);
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (stream.Position + payload.Length + Utf8.GetByteCount(relative) + 80 > ContainerLimit) break;
            writer.Write(relative);
            writer.Write(SHA256.HashData(Utf8.GetBytes(source)));
            writer.Write(SHA256.HashData(payload));
            writer.Write(payload.Length);
            writer.Write(payload);
            count++;
        }
        return count != 0;
    }

    internal static string? Read(GameScript script)
    {
        if (PackagedIndex.Value?.GetValueOrDefault(script.Path) is not { } entry) return null;
        using var stream = OpenResource();
        return stream == null ? null : ReadEntry(stream, entry, script.Source, null);
    }

    internal static string? Read(Stream stream, string path, string source, byte[]? key) =>
        ReadIndex(stream)?.GetValueOrDefault(path) is { } entry ? ReadEntry(stream, entry, source, key) : null;

    private static Stream? OpenResource() => typeof(SceneCompilationCache).Assembly.GetManifestResourceStream(ResourceName);

    private static Dictionary<string, Entry>? ReadIndex(Stream stream)
    {
        try
        {
            if (stream.Length is < 4 or > ContainerLimit) return null;
            using var reader = new BinaryReader(stream, Utf8, leaveOpen: true);
            if (reader.ReadInt32() != Version) return null;
            var entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            while (stream.Position < stream.Length)
            {
                if (entries.Count == EntryLimit) return null;
                string path = reader.ReadString();
                byte[] source = reader.ReadBytes(32);
                byte[] payload = reader.ReadBytes(32);
                int size = reader.ReadInt32();
                if (size is < 1 or > ArtifactLimit + 36 || size > stream.Length - stream.Position ||
                    !entries.TryAdd(path, new(source, payload, stream.Position, size))) return null;
                stream.Seek(size, SeekOrigin.Current);
            }
            return entries;
        }
        catch (Exception error) when (error is IOException or ArgumentException or FormatException) { return null; }
    }

    private static string? ReadEntry(Stream stream, Entry entry, string source, byte[]? key)
    {
        if (!SHA256.HashData(Utf8.GetBytes(source)).AsSpan().SequenceEqual(entry.SourceHash)) return null;
        try
        {
            stream.Seek(entry.Offset, SeekOrigin.Begin);
            byte[] payload = new byte[entry.Size];
            stream.ReadExactly(payload);
            if (!SHA256.HashData(payload).AsSpan().SequenceEqual(entry.PayloadHash)) return null;
            // Artifacts are Lua text, so the existing text-only loader and
            // sandbox remain responsible for binding and executing scenes.
            return Utf8.GetString(ScriptProtection.Decode(payload, key));
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException) { return null; }
    }
}
