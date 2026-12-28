// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using KNE.Plugins.Sdk;

namespace KNE;

internal readonly record struct ExtensionSubscription(string ContributionId, string EventName);

/// <summary>One lease per callback. Closing it severs references to the session, even if a plugin retains it.</summary>
internal sealed class ExtensionTurn : IExtensionContext, IDisposable
{
    private readonly CancellationToken token;
    private readonly AdmittedExtension entry;
    private ExtensionCatalog? catalog;
    private PluginAssets? assets;
    private readonly string root;
    private readonly List<ExtensionSubscription>? subscriptions;
    private static readonly JsonElement Empty = JsonElement.Parse("null");
    private readonly JsonElement initial;
    internal JsonElement? PendingState { get; private set; }

    internal ExtensionTurn(ExtensionCatalog catalog, AdmittedExtension entry, string root, PluginAssets assets,
        CancellationToken token, List<ExtensionSubscription>? subscriptions, JsonElement initial)
    {
        this.catalog = catalog;
        this.entry = entry;
        this.root = root;
        this.assets = assets;
        this.token = token;
        this.subscriptions = subscriptions;
        this.initial = initial.ValueKind == JsonValueKind.Undefined ? Empty : initial;
    }

    private ExtensionCatalog Current
    {
        get
        {
            ObjectDisposedException.ThrowIf(catalog == null, this);
            token.ThrowIfCancellationRequested();
            return catalog;
        }
    }

    public ExtensionRole Role => Current.Role;
    public string ExtensionId => entry.Manifest.Id;

    // A turn never receives the session dictionary. An exception, cancellation
    // or invalid result discards this local write without touching other IDs.
    public JsonElement State
    {
        get { _ = Current; return PendingState ?? initial; }
        set { _ = Current; PendingState = ExtensionSnapshot.Copy(value); }
    }

    public void Subscribe(string contributionId, string eventName)
    {
        _ = Current;
        if (subscriptions == null) throw new InvalidOperationException("Подписка доступна только при инициализации.");
        if (!entry.Contributions.Any(item => item.Id == contributionId))
            throw new InvalidOperationException("Регистрация недоступна для текущей роли.");
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);
        var subscription = new ExtensionSubscription(contributionId, eventName);
        if (eventName.Length > 160 || subscriptions.Count >= 256 || subscriptions.Contains(subscription))
            throw new InvalidOperationException("Некорректная или повторная подписка.");
        subscriptions.Add(subscription);
    }

    private void Demand(ExtensionPermission permission)
    {
        Current.Demand(ExtensionId);
        if (!entry.Manifest.Permissions.Contains(permission))
            throw new UnauthorizedAccessException($"Не запрошено право {permission}.");
    }

    private const int TextLimit = 256 * 1024;

    public string ReadText(string relativePath)
    {
        Demand(ExtensionPermission.FileSystem);
        foreach (var part in relativePath.Split('/', '\\')) PathSafety.ValidateFileName(part);
        using var stream = File.OpenRead(PathSafety.ResolveRelative(root, relativePath));
        if (stream.Length > TextLimit) throw new InvalidDataException("Текст больше 256 КиБ.");
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        return new UTF8Encoding(false, true).GetString(bytes);
    }

    public string HttpGet(string url)
    {
        Demand(ExtensionPermission.Network);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        byte[] bytes = assets!.SendAsync(request, token).GetAwaiter().GetResult();
        if (bytes.Length > TextLimit) throw new InvalidDataException("Ответ больше 256 КиБ.");
        return new UTF8Encoding(false, true).GetString(bytes);
    }

    public void Dispose()
    {
        catalog = null;
        assets = null;
    }
}
