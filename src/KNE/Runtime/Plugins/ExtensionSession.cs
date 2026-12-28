// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using System.IO;
using System.Text.Json;
using KNE.Plugins.Sdk;

namespace KNE;

/// <summary>One serial execution lane per host, shared by startup, callbacks and shutdown.</summary>
internal sealed class ExtensionSession : IAsyncDisposable
{
    private readonly string root;
    private readonly PluginAssets assets;
    private ExtensionCatalog? sourceCatalog;
    private Func<string, string, string>? luaEntryPoint;
    private ExtensionCatalog Catalog => sourceCatalog ?? throw new ObjectDisposedException(nameof(ExtensionSession));
    private readonly Dictionary<string, ExtensionInstance> active = new(StringComparer.Ordinal);
    private readonly Dictionary<(ExtensionKind Kind, string Id), string> routes = [];
    private readonly SemaphoreSlim lane = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int closing;

    internal ExtensionSession(ExtensionCatalog catalog, string root, ProjectSecuritySettings policy,
        Func<string, string, string>? luaEntryPoint)
    {
        sourceCatalog = catalog;
        // Index only the contributions admitted for this role, including
        // deferred ones. No reflection or full catalog scan on block execution.
        foreach (var item in catalog.Entries)
            foreach (var registration in item.Contributions)
                routes.Add((registration.Kind, registration.Id), item.Manifest.Id);
        this.luaEntryPoint = luaEntryPoint;
        this.root = root;
        assets = new PluginAssets(root, policy);
    }

    private static (int Priority, string Code) Prepare(AdmittedExtension item)
    {
        if (!ScriptPaths.IsLuaPath(item.Source)) return (0, item.Code!);
        var source = VisualLua.PrepareProjectSource(item.Source, item.Code!);
        var (priority, body) = StartupScripts.Declaration(source);
        return (priority ?? 0, body);
    }

    internal Task StartAsync(CancellationToken token) => RunAsync(ct =>
    {
        // Sort only eager modules. Stable order preserves the catalog order
        // for ties, without reading any deferred source for its priority.
        var eager = Catalog.Entries.Where(item => !item.Deferred).Select(item =>
        {
            ct.ThrowIfCancellationRequested();
            return (Item: item, Prepared: Prepare(item));
        });
        foreach (var next in eager.OrderBy(next => next.Prepared.Priority))
            Activate(next.Item, next.Prepared.Code, ct);
        return ValueTask.FromResult(true);
    }, token);

    private ExtensionInstance Activate(AdmittedExtension entry, string code, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string id = entry.Manifest.Id;
        Catalog.Demand(id);
        ExtensionInstance? candidate = null;
        try
        {
            candidate = new(entry, code, token, luaEntryPoint);
            var subscriptions = new List<ExtensionSubscription>();
            using var turn = new ExtensionTurn(Catalog, entry, root, assets, token, subscriptions);
            candidate.Initialize(turn, subscriptions, token);
            Catalog.Demand(id);
            token.ThrowIfCancellationRequested();
            active.Add(id, candidate);
            return candidate;
        }
        catch (Exception error)
        {
            candidate?.Dispose();
            token.ThrowIfCancellationRequested();
            throw Failure(entry, error);
        }
    }

    // Exceptions with plugin stack frames can keep a collectible assembly
    // alive as long as a diagnostic is visible. Copy only stable diagnostics.
    private static PluginSourceException Failure(AdmittedExtension entry, Exception error) =>
        new(entry.Source, (error as PluginSourceException)?.Line, $"{entry.Manifest.Id}: {error.Message}");

    private ExtensionInstance Require(string id, CancellationToken token)
    {
        if (active.TryGetValue(id, out var existing)) return existing;
        var item = Catalog.PrepareDeferred(id, token);
        return Activate(item, Prepare(item).Code, token);
    }

    internal Task IncludeAsync(string id, CancellationToken token = default) => RunAsync(ct =>
    {
        Catalog.Demand(id);
        Require(id, ct);
        return ValueTask.FromResult(true);
    }, token);

    internal Task<JsonElement> InvokeAsync(ExtensionKind kind, string id, string action, JsonElement payload,
        CancellationToken token = default)
    {
        var request = new ExtensionEvent(id, action, payload);
        return RunAsync(ct =>
        {
            return InvokeCore(Require(routes[(kind, id)], ct), request, ct);
        }, token);
    }

    internal async Task<int> ExecuteBlockAsync(string id, JsonElement parameters, int outputCount,
        CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(outputCount);
        var result = await InvokeAsync(ExtensionKind.Block, id, "execute", parameters, token).ConfigureAwait(false);
        // Graph ports are one-based. Only a terminal block has output 0.
        if (result.ValueKind != JsonValueKind.Number || !result.TryGetInt32(out int output) ||
            (outputCount == 0 ? output != 0 : output < 1 || output > outputCount))
            throw new InvalidDataException($"Блок {id} вернул недопустимый номер выхода.");
        return output;
    }

    internal Task<ImmutableArray<JsonElement>> PublishAsync(string name, JsonElement payload, CancellationToken token = default)
    {
        var snapshot = payload.Clone();
        return RunAsync<ImmutableArray<JsonElement>>(async ct =>
        {
            var results = ImmutableArray.CreateBuilder<JsonElement>();
            foreach (var module in active.Values)
                foreach (var subscription in module.Subscriptions)
                    if (subscription.EventName == name)
                        results.Add(await InvokeCore(module, new(subscription.ContributionId, name, snapshot), ct)
                            .ConfigureAwait(false));
            return results.ToImmutable();
        }, token);
    }

    private async ValueTask<JsonElement> InvokeCore(ExtensionInstance module, ExtensionEvent message, CancellationToken token)
    {
        var entry = module.Entry;
        // Check the final route for both direct calls and event subscribers.
        if (Catalog.Role != ExtensionRole.Worker && message.Action == "execute" &&
            entry.Contributions.Any(c => c.Kind == ExtensionKind.Block && c.Id == message.ContributionId))
            throw new InvalidOperationException("Блок исполняется только в Lua-worker.");
        Catalog.Demand(entry.Manifest.Id);
        using var turn = new ExtensionTurn(Catalog, entry, root, assets, token, null);
        try
        {
            var result = await module.InvokeAsync(new(message.ContributionId, message.Action, message.Payload)
                { Context = turn }, token).ConfigureAwait(false);
            Catalog.Demand(entry.Manifest.Id);
            return result;
        }
        catch (Exception error)
        {
            token.ThrowIfCancellationRequested();
            throw Failure(entry, error);
        }
    }

    private async Task<T> RunAsync<T>(Func<CancellationToken, ValueTask<T>> action, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref closing) != 0, this);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, token);
        await lane.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            linked.Token.ThrowIfCancellationRequested();
            if (Volatile.Read(ref closing) != 0) throw new OperationCanceledException(linked.Token);
            var value = await action(linked.Token).ConfigureAwait(false);
            linked.Token.ThrowIfCancellationRequested();
            if (Volatile.Read(ref closing) != 0) throw new OperationCanceledException(linked.Token);
            return value;
        }
        finally { lane.Release(); }
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref closing, 1) == 0) _ = DrainAsync();
        return new(stopped.Task);
    }

    private async Task DrainAsync()
    {
        try
        {
            // Signal the running callback and queued callers first. Never
            // dispose the VM or unload an assembly under a suspended callback.
            try { await lifetime.CancelAsync().ConfigureAwait(false); }
            catch (AggregateException error) { EngineDiagnostics.Trace("Отмена SDK v2", error.Message); }
            await lane.WaitAsync().ConfigureAwait(false);
            try
            {
                foreach (var module in active.Values.Reverse()) module.Dispose();
                active.Clear();
                routes.Clear();
                // A stale caller can retain the session handle. Drop source
                // snapshots and the grant provider as soon as the lane drains.
                sourceCatalog = null;
                luaEntryPoint = null;
                assets.Dispose();
                lifetime.Dispose();
            }
            finally { lane.Release(); }
            stopped.TrySetResult();
        }
        catch (Exception error) { stopped.TrySetException(error); }
    }
}
