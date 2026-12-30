// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KNE.Plugins.Sdk;

namespace KNE;

internal sealed record ExtensionRequest(string Name, string Id, string File, string Source,
    ImmutableArray<ExtensionPermission> Permissions, string Revision)
{
    internal bool TrustedCode => Source.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
    internal string Description => $"{Name} ({Id})\n{File}\n{Source}\nПрава — " +
        (Permissions.IsEmpty ? "нет" : string.Join(", ", Permissions));
}

// Keep exactly one approved revision per installation and manifest. Returning
// to an older version after an upgrade also requires a fresh decision.
internal sealed class ExtensionConsents(string directory, string project)
{
    private string Receipt(ExtensionRequest request) => Path.Combine(directory,
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new[] { project, request.File, request.Id }))) + ".grant");

    internal bool Approved(ExtensionRequest request)
    {
        var file = new FileInfo(Receipt(request));
        return file.Exists && file.Length == 64 && File.ReadAllText(file.FullName) == request.Revision;
    }

    internal void Remember(ExtensionRequest request)
    {
        Directory.CreateDirectory(directory);
        string file = Receipt(request);
        string temp = file + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                stream.Write(Encoding.ASCII.GetBytes(request.Revision));
            File.Move(temp, file, true);
        }
        finally { File.Delete(temp); }
    }
}

internal sealed partial class ExtensionCatalog
{
    private bool approved;
    private readonly Dictionary<string, ExtensionRequest> requests = new(StringComparer.Ordinal);
    private Func<byte[],byte[]> decode = bytes => bytes;
    private NativePolicy policy = new();
    private string root = "";
    internal IEnumerable<ExtensionRequest> Requests => requests.Values;

    internal static ExtensionCatalog Inspect(string root, ExtensionRole role, string mode,
        Func<byte[],byte[]> decode, IEnumerable<string>? globals = null, IEnumerable<string>? disabled = null, bool includeProject = true)
    {
        root = PathSafety.NormalizeDirectory(root);
        var policy = NativePolicy.Load(root);
        var access = new PluginPreflight(role, policy.AllowPlugins,
            (disabled ?? []).ToImmutableHashSet(StringComparer.OrdinalIgnoreCase));
        ExtensionCatalog? catalog = null;
        var admission = new ExtensionAdmission(() => access, policy, mode,
            (_, _, id) => catalog?.approved == true ? catalog.requests[id].Permissions.ToImmutableHashSet() : [],
            role == ExtensionRole.Worker ? null : UiVersion());
        catalog = Discover(root, admission, globals, includeProject, default, null);
        catalog.root = root;
        catalog.policy = policy;
        catalog.decode = decode;
        foreach (var item in catalog.admitted.Values)
        {
            byte[] raw = Raw(item);
            var name = item.Manifest.Name ?? item.Manifest.Id;
            if (name.Length > 160 || name.Any(char.IsControl)) throw new InvalidDataException("Некорректное имя расширения.");
            catalog.requests.Add(item.Manifest.Id, new(name, item.Manifest.Id, item.File, item.Source,
                item.Manifest.Permissions, Revision(item, raw)));
        }
        return catalog;
    }

    // The headless worker must never resolve UI assemblies, even for an
    // extension that also declares a component in another role.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static Version? UiVersion() => typeof(global::Lidara.UI.Core.UiElement).Assembly.GetName().Version;

    private static byte[] Raw(Candidate item)
    {
        if (!item.Snapshot.AsSpan().SequenceEqual(ReadManifest(item.Root, item.File)) ||
            ResolveSource(item.Root, Relative(item.Root, item.Manifest.Source)) != item.Source)
            throw new InvalidDataException($"Изменился манифест или путь расширения {item.Manifest.Id}.");
        return ReadBounded(item.Source, 8 * 1024 * 1024 + 36);
    }

    private static string Revision(Candidate item, byte[] raw) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new[] {
            item.File, item.Source, Convert.ToHexString(SHA256.HashData(item.Snapshot)), Convert.ToHexString(SHA256.HashData(raw))
        })));

    private string ReadReviewed(Candidate item)
    {
        // Hash and decode the same buffer, including the BOM and release envelope.
        byte[] raw = Raw(item);
        if (!approved || Revision(item, raw) != requests[item.Manifest.Id].Revision)
            throw new InvalidDataException($"Изменён исходник расширения {item.Manifest.Id}.");
        using var reader = new StreamReader(new MemoryStream(decode(raw)), new UTF8Encoding(false,true), true);
        return reader.ReadToEnd();
    }

    internal bool Contains(ExtensionKind kind,string id) =>
        Entries.Any(e=>e.Contributions.Any(c=>c.Kind==kind && c.Id==id));

    internal IReadOnlyDictionary<string,string> Ticket() => approved
        ? requests.ToDictionary(p => p.Key, p => p.Value.Revision)
        : throw new UnauthorizedAccessException();

    internal void Accept(IReadOnlyDictionary<string,string> grants)
    {
        if (approved || requests.Count != grants.Count ||
            requests.Values.Any(r => !grants.TryGetValue(r.Id, out var value) || value != r.Revision))
            throw new UnauthorizedAccessException("Состав или версия расширений изменились.");
        approved = true;
        try
        {
            Entries = [.. admitted.Values.Select(item =>
            {
                Demand(item.Manifest.Id);
                bool lazy = item.Manifest.LoadOnDemand && Role != ExtensionRole.Editor;
                if (lazy && Revision(item, Raw(item)) != requests[item.Manifest.Id].Revision)
                    throw new InvalidDataException($"Изменён исходник расширения {item.Manifest.Id}.");
                return Prepare(item, lazy);
            })];
        }
        catch { approved = false; throw; }
    }

    internal async Task<ExtensionSession> StartAsync(CancellationToken token = default, JsonElement? state = null)
    {
        if (!approved) throw new UnauthorizedAccessException();
        var session = new ExtensionSession(this, root, policy, state);
        try { await session.StartAsync(token).ConfigureAwait(false); return session; }
        catch { await session.DisposeAsync().ConfigureAwait(false); throw; }
    }

    internal static async Task AuthorizeAsync(ExtensionCatalog[] catalogs, ExtensionConsents store,
        Func<ExtensionRequest,bool,Task<bool>> ask, bool standalone, CancellationToken token = default,
        string? gameRevision = null)
    {
        var requests = catalogs.SelectMany(c => c.Requests).DistinctBy(r => r.Revision).ToArray();
        // Trust in native code and permission grants are separate decisions.
        // Never start one role while a different role still awaits approval.
        // Trust covers this build and the exact set of native-code modules.
        // Persist it separately, only once every individual grant is accepted.
        var code = requests.Where(r=>r.TrustedCode).OrderBy(r=>r.Revision).ToArray();
        ExtensionRequest? trust = null;
        if (standalone && code.Length>0)
        {
            string revision=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
                new { gameRevision, modules=code.Select(r=>r.Revision) })));
            trust=new("C#","game-trust","",string.Join("\n",code.Select(c=>c.Source)),[],revision);
            if (!store.Approved(trust) && !await ask(trust,true))
                throw new OperationCanceledException("Доверие к игре не предоставлено.");
        }
        var pending = requests.Where(r => !store.Approved(r)).ToArray();
        foreach (var request in pending)
        {
            token.ThrowIfCancellationRequested();
            if (!await ask(request,false))
                throw new OperationCanceledException("Подключение расширения отменено.");
        }
        token.ThrowIfCancellationRequested();
        foreach (var catalog in catalogs)
            catalog.Accept(catalog.requests.ToDictionary(p => p.Key, p => p.Value.Revision));
        foreach (var request in pending) store.Remember(request);
        if (trust!=null && !store.Approved(trust)) store.Remember(trust);
    }
}
