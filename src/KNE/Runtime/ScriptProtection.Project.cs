// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;

namespace KNE;

internal static partial class ScriptProtection
{
    internal static async Task EncryptProjectAsync(string root, byte[] key, CancellationToken token)
    {
        foreach (string path in ProjectLoader.EnumerateFiles(root, token).Files.Where(IsScript))
        {
            token.ThrowIfCancellationRequested(); byte[] plain = await File.ReadAllBytesAsync(path, token); await File.WriteAllBytesAsync(path, Encrypt(plain, key), token);
        }
    }
}
