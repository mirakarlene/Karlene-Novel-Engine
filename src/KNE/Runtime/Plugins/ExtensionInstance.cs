// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Runtime.Loader;
using System.Text.Json;
using KNE.Plugins.Sdk;

namespace KNE;

// No registration stores a plugin delegate. Event routes carry IDs and are
// published together with this instance only after initialization succeeds.
internal sealed class ExtensionInstance : IDisposable
{
    internal AdmittedExtension Entry { get; }
    private IExtension? instance;
    private AssemblyLoadContext? loader;
    internal ExtensionSubscription[] Subscriptions { get; private set; } = [];

    internal ExtensionInstance(AdmittedExtension entry, string code, CancellationToken token)
    {
        Entry = entry;
        if (ScriptPaths.IsLuaPath(entry.Source))
        {
            instance = new LuaExtension(code, entry);
            return;
        }
        var result = CSharpPluginCompiler.CompileExtension(entry.Source, code, token,
            entry.Contributions.Any(c => c.View == ViewMode.Lidara));
        instance = result.Instance;
        loader = result.Context;
    }

    internal IExtension Provider => instance ?? throw new ObjectDisposedException(nameof(ExtensionInstance));

    internal void Initialize(ExtensionTurn turn, List<ExtensionSubscription> subscriptions, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (instance is IExtensionStartup startup) startup.Initialize(turn, token);
        token.ThrowIfCancellationRequested();
        Subscriptions = subscriptions.ToArray();
    }

    internal async ValueTask<JsonElement> InvokeAsync(ExtensionEvent message, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var result = await instance!.InvokeAsync(message, token).ConfigureAwait(false);
        // An extension may ignore cancellation or complete after its host
        // has been replaced. Never commit such a response to the next turn.
        token.ThrowIfCancellationRequested();
        return result.Clone();
    }

    public void Dispose()
    {
        var owned = Interlocked.Exchange(ref instance, null);
        if (owned == null) return;
        Subscriptions = [];
        try { owned.Dispose(); }
        catch (Exception error) { EngineDiagnostics.Trace("Остановка расширения SDK v2", error.Message); }
        finally
        {
            if (loader != null) PluginAssemblyLifetime.Unload(loader, owned.GetType().Assembly);
            loader = null;
        }
    }
}
