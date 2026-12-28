// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace KNE;

internal static class PluginAssemblyLifetime
{
    // One collectible context owns one in-memory SDK v1 assembly. Keep its
    // identity across Unload, including when the constructor never returned.
    internal static void Unload(AssemblyLoadContext context, Assembly? assembly)
    {
        context.Unload();
        if (assembly is not { IsCollectible: true }) return;
        try
        {
            ForgetXamlName(assembly);
        }
        catch (Exception error)
        {
            // A servicing update may change WPF internals. Never replace the
            // plugin's original exception or prevent the next plugin unloading.
            EngineDiagnostics.Trace("Выгрузка плагина SDK v1 · System.Xaml", error.Message);
        }
    }

    private static void ForgetXamlName(Assembly assembly)
    {
        // CLR namespace resolution scans assemblies unrelated to the requested
        // type. System.Xaml 11 caches their names with strong keys even for
        // collectible LoadFromStream assemblies. There is no public eviction API.
        // Do not load WPF in a worker that has never used it.
        const string identity = "System.Xaml, Version=11.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089";
        var xaml = AssemblyLoadContext.Default.Assemblies.FirstOrDefault(a => a.FullName == identity);
        var helper = xaml?.GetType("System.Xaml.SafeSecurityHelper");
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var gate = helper?.GetField("syncObject", flags)?.GetValue(null);
        var names = helper?.GetField("_assemblies", flags);
        if (gate?.GetType() != typeof(object) || names?.FieldType != typeof(Dictionary<object, AssemblyName>))
            return;

        // Share the reader's monitor. Only remove the exact retired assembly,
        // never other plugins, WPF type registrations or the cache itself.
        lock (gate)
        {
            if (names.GetValue(null) is Dictionary<object, AssemblyName> entries)
                entries.Remove(assembly);
        }

        // WPF can take another AppDomain snapshot between Unload and the
        // collection of the assembly (e.g. the next WPF layout pass). Keep
        // only a weak identity for this interval, never the plugin or its ALC.
        _ = new LateLookup(assembly, gate, names);
    }

    private sealed class LateLookup(Assembly assembly, object gate, FieldInfo names)
    {
        // The handle must outlive the collection of this notification itself.
        // A WeakReference wrapper could be finalized in that same collection.
        private WeakGCHandle<Assembly> retired = new(assembly);
        private int lastEviction = GC.CollectionCount(GC.MaxGeneration);

        ~LateLookup()
        {
            try
            {
                if (!Environment.HasShutdownStarted && retired.TryGetTarget(out var target) && Retry(target))
                {
                    GC.ReRegisterForFinalize(this);
                    return;
                }
            }
            catch (Exception)
            {
                // Optional cleanup cannot call into UI or propagate an error
                // on the finalizer thread, even during process shutdown.
            }
            if (retired.IsAllocated) retired.Dispose();
        }

        private bool Retry(Assembly target)
        {
            // Never wait behind a XAML reader on the finalizer thread.
            // A Gen 0 collection may finalize this notification long before a
            // promoted plugin can die. Keep watching until a full collection
            // after the last eviction, even if a different WPF root survives.
            if (!Monitor.TryEnter(gate)) return true;
            try
            {
                if (names.GetValue(null) is Dictionary<object, AssemblyName> entries && entries.Remove(target))
                    lastEviction = GC.CollectionCount(GC.MaxGeneration);
                return lastEviction == GC.CollectionCount(GC.MaxGeneration);
            }
            finally { Monitor.Exit(gate); }
        }
    }
}
