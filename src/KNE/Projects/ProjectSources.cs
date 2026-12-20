// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;

namespace KNE;

// Editor readers may overlay open buffers, including files not saved yet.
// Keep path checks ahead of draft access and preserve each consumer's limits.
internal sealed class ProjectSources(string root, IReadOnlyDictionary<string, string>? drafts = null)
{
    internal const int Limit = 8 * 1024 * 1024;

    internal IEnumerable<string> Paths(IEnumerable<string> saved, Func<string, bool> include) =>
        saved.Concat(drafts?.Keys ?? []).Where(include).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase);

    internal string Read(string candidate, bool checkSize = false)
    {
        string full = PathSafety.EnsureInside(root, candidate);
        if (checkSize && File.Exists(full) && new FileInfo(full).Length > Limit) throw TooLarge();
        string text = drafts?.GetValueOrDefault(full) ?? ScriptProtection.ReadText(full);
        if (checkSize && text.Length > Limit) throw TooLarge();
        return text;

        static InvalidDataException TooLarge() => new("Сценарий больше 8 МБ.");
    }
}
