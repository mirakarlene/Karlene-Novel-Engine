// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using System.IO;
using System.Text;
using KNE.Plugins.Sdk;

namespace KNE;

/// <summary>Internal admission result for one role. Only the matching contributions may be registered.</summary>
internal sealed record AdmittedExtension(ExtensionManifest Manifest, string Source,
    ImmutableArray<Contribution> Contributions, string? Readme, string? License, string? Code)
{
    internal bool Deferred => Code == null;
}

/// <summary>Validated sources for a single session. No calls to extension code.</summary>
internal sealed partial class ExtensionCatalog
{
    private sealed record Candidate(string File, string Root, string Source, ExtensionManifest Manifest, byte[] Snapshot, bool Global);

    private readonly ExtensionAdmission admission;
    private readonly Dictionary<string, Candidate> admitted = new(StringComparer.Ordinal);
    internal ExtensionRole Role => admission.Role;
    internal ImmutableArray<AdmittedExtension> Entries { get; private set; } = [];

    private ExtensionCatalog(ExtensionAdmission admission) => this.admission = admission;

    internal static ExtensionCatalog Discover(string project, ExtensionAdmission admission,
        IEnumerable<string>? applicationManifests, bool includeProject, CancellationToken token,
        IReadOnlyDictionary<string, string>? selected)
    {
        token.ThrowIfCancellationRequested();
        var result = new ExtensionCatalog(admission);
        if (!admission.Enabled) return result;
#if !KNE_SDK_HOST
        PluginPrivileges.EnsureUserProcess();
#endif
        var candidates = new List<Candidate>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var registrations = new HashSet<(ExtensionKind, string)>();

        // Validate the entire set before opening even the first source. This
        // also reserves IDs of deferred contributions before an include.
        void Add(string file, string root, bool global)
        {
            token.ThrowIfCancellationRequested();
            if (admission.Disabled(file) || selected != null && !selected.ContainsKey(file)) return;
            byte[] snapshot = ReadManifest(root, file);
            ExtensionManifest manifest;
            try
            {
                manifest = ExtensionManifest.Parse(snapshot.AsSpan().StartsWith(Encoding.UTF8.Preamble)
                    ? snapshot.AsSpan(Encoding.UTF8.Preamble.Length) : snapshot);
            }
            catch (Exception e) when (e is System.Text.Json.JsonException or InvalidDataException)
            {
                throw new InvalidDataException($"{file} — требуется манифест SDK v2. {e.Message}", e);
            }
            // A profile pins both path and ID, even for modules requesting
            // zero permissions (which never need to call the grant provider).
            if (selected != null && selected[file] != manifest.Id)
                throw new InvalidDataException($"ID расширения не совпадает с профилем: {file}");
            string requested = Relative(root, manifest.Source);
            if (admission.Disabled(requested)) return;
            var source = ResolveSource(root, requested);
            if (admission.Disabled(source)) return;
            if (!ids.Add(manifest.Id) || !sources.Add(source))
                throw new InvalidDataException($"Повторный ID или исходник плагина {manifest.Id}.");
            if (global && manifest.LoadOnDemand)
                throw new InvalidDataException("Отложенная загрузка доступна только плагинам проекта.");
            if (!manifest.Roles.Contains(admission.Role)) return;
            foreach (var item in manifest.Contributions.Where(item => item.AppliesTo(admission.Role)))
                if (!registrations.Add((item.Kind, item.Id)))
                    throw new InvalidDataException($"Повторная регистрация {item.Kind} {item.Id}.");
            candidates.Add(new(file, root, source, manifest, snapshot, global));
        }

        int count = 0;
        foreach (var path in applicationManifests ?? [])
        {
            if (++count > 64)
                throw new InvalidDataException("Не более 64 глобальных расширений.");
            if (!Path.IsPathFullyQualified(path) || path.Length > 4096 ||
                !path.EndsWith(".kneplugin.json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Выберите манифест .kneplugin.json по полному пути.");
            string file = Path.GetFullPath(path);
            Add(file, Path.GetDirectoryName(file)!, true);
        }
        if (includeProject)
        {
            string folder = PathSafety.ResolveRelative(project, "plugins");
            if (selected != null || Directory.Exists(folder))
            {
                // An explicit editor profile selects a closed set of files.
                // Include missing selections so a typo fails before starting any code.
                var files = (selected == null ? Directory.EnumerateFiles(folder, "*.kneplugin.json") :
                    selected.Keys.Where(file => string.Equals(Path.GetDirectoryName(file),folder,
                        StringComparison.OrdinalIgnoreCase))).Take(65).ToArray();
                if (files.Length > 64) throw new InvalidDataException("Не более 64 расширений проекта.");
                foreach (string file in files.Order(StringComparer.Ordinal)) Add(file, project, false);
            }
        }

        foreach (var item in candidates)
        {
            token.ThrowIfCancellationRequested();
#if KNE_SDK_HOST
            admission.Validate(item.Manifest, item.Source);
#else
            admission.Demand(item.Manifest, item.File, item.Source);
#endif
        }

        var entries = ImmutableArray.CreateBuilder<AdmittedExtension>(candidates.Count);
        foreach (var item in candidates)
        {
            token.ThrowIfCancellationRequested();
            bool defer = !item.Global && item.Manifest.LoadOnDemand && admission.Role != ExtensionRole.Editor;
#if KNE_SDK_HOST
            // No executable bytes enter a session until all prompts have succeeded.
            defer = true;
#endif
            result.admitted.Add(item.Manifest.Id, item);
            entries.Add(result.Prepare(item, defer));
        }
        result.Entries = entries.MoveToImmutable();
        return result;
    }

    // Only IDs discovered in this session can be requested. A changed
    // declaration or Lua twin requires a new discovery and conflict check.
    internal AdmittedExtension PrepareDeferred(string id, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!admitted.TryGetValue(id, out var item) || !item.Manifest.LoadOnDemand || Role == ExtensionRole.Editor)
            throw new KeyNotFoundException(id);
        if (!admission.Enabled || admission.Disabled(item.File))
            throw new InvalidOperationException("Загрузка расширения отключена.");
        PluginPrivileges.EnsureUserProcess();
        // Compare original bytes, including optional metadata. Serializing
        // again would expand non-ASCII text and could exceed the input limit.
        if (!item.Snapshot.AsSpan().SequenceEqual(ReadManifest(item.Root, item.File)))
            throw new InvalidDataException($"Манифест плагина {id} изменён.");
        admission.Demand(item.Manifest, item.File, item.Source);
        return Prepare(item, false);
    }

    // Permissions granted for admission can be revoked while a session is
    // running. Recheck before executing or lending access to a resource.
    internal void Demand(string id)
    {
#if KNE_SDK_HOST
        if (!approved) throw new UnauthorizedAccessException("Нет согласия на подключение расширений.");
#endif
        var item = admitted[id];
        if (!admission.Enabled || admission.Disabled(item.File))
            throw new InvalidOperationException("Загрузка расширения отключена.");
        admission.Demand(item.Manifest, item.File, item.Source);
    }

    private AdmittedExtension Prepare(Candidate item, bool defer)
    {
        string directory = Path.GetDirectoryName(item.File)!;
        var manifest = item.Manifest;
        var readme = ReadDocument(directory, manifest.ReadmeFile) ?? manifest.Readme;
        var license = ReadDocument(directory, manifest.LicenseFile) ?? manifest.License;
        var source = ResolveSource(item.Root, Relative(item.Root, manifest.Source));
        if (!string.Equals(item.Source, source, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Изменился путь исходника плагина {manifest.Id}.");
        return new(manifest, item.Source, [.. manifest.Contributions.Where(c => c.AppliesTo(admission.Role))],
            readme, license, defer ? null :
#if KNE_SDK_HOST
            ReadReviewed(item));
#else
            ScriptProtection.ReadText(item.Source));
#endif
    }

    private static byte[] ReadManifest(string root, string file)
    {
        PathSafety.EnsureInside(root, file);
        return ReadBounded(file, ExtensionManifest.MaximumBytes);
    }

    private static string ResolveSource(string root, string path)
    {
        if (!ScriptPaths.IsLuaPath(path) && !path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Расширение требует исходник .cs, .lua или .vlua.");
        // The fallback file can itself be a link, including after discovery.
        return PathSafety.EnsureInside(root, VisualLua.ResolveTwin(path));
    }

    private static string Relative(string root, string relative)
    {
        // Reject drive-qualified segments, device names and alternate streams
        // before interpreting a publisher-supplied path on Windows.
        foreach (var segment in relative.Split('/', '\\')) PathSafety.ValidateFileName(segment);
        return PathSafety.ResolveRelative(root, relative);
    }

    private static string? ReadDocument(string directory, string? relative) => relative == null ? null :
        new UTF8Encoding(false, true).GetString(ReadBounded(Relative(directory, relative), 256 * 1024));

    private static byte[] ReadBounded(string path, int maximum)
    {
        using var stream = File.OpenRead(path);
        long length = stream.Length;
        if (length > maximum) throw new InvalidDataException($"Файл {Path.GetFileName(path)} превышает лимит.");
        var bytes = new byte[(int)length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
