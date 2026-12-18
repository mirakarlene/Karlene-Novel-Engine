// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Security.Cryptography;
using Xunit;

namespace KNE.Tests.Compatibility;

internal sealed class CompatibilityProject : IDisposable
{
    // Locate the checkout that owns the test output. CI may map compiler paths to a virtual root.
    private static string SourceDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "KNE.Tests.csproj")))
                return Path.Combine(dir.FullName, "Compatibility");
        throw new DirectoryNotFoundException("Run the compatibility suite from the KNE.Tests checkout.");
    }
    private static readonly string Source = SourceDirectory();
    private static readonly Dictionary<string, string> Hashes = File.ReadAllLines(Path.Combine(Source, "SHA256SUMS"))
        .Select(line => line.Split("  ")).ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);

    public string Root { get; }
    public Task<ProjectInfo> LoadAsync() => ProjectLoader.LoadProjectAsync(Root);

    public CompatibilityProject(string id)
    {
        string prefix = $"Fixtures/{id}/";
        string original = Path.Combine(Source, prefix);
        var files = Directory.EnumerateFiles(original, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(Source, path).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();
        // Catch new files as well as deleted ones. A stray script could change init order or invalidate a slot.
        Assert.NotEmpty(files);
        Assert.Equal(Hashes.Keys.Where(path => path.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal), files);
        Root = Directory.CreateTempSubdirectory($"kne-compat-{id}-").FullName;
        try
        {
            foreach (string file in files)
            {
                string target = Path.Combine(Root, file[prefix.Length..]);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, VerifiedBytes(file));
            }
        }
        catch { Dispose(); throw; }
    }

    private static byte[] VerifiedBytes(string file)
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(Source, file));
        string actual = Convert.ToHexString(SHA256.HashData(bytes));
        Assert.True(actual == Hashes[file], $"SHA-256 {file}: {actual}, expected {Hashes[file]}");
        return bytes;
    }

    public static string Baseline(string name) =>
        System.Text.Encoding.UTF8.GetString(VerifiedBytes("Baseline/" + name));

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
