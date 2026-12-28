// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using KNE.Tests.Compatibility;
using Xunit;

namespace KNE.Tests.Phase4;

public sealed class ShellPluginTests
{
    internal static byte[] Binary(string role)
    {
        var manifest = JsonSerializer.Deserialize<JsonElement>(ShellTrace.Read("assemblies.json"));
        var source = Encoding.UTF8.GetBytes(ShellTrace.Read("LegacyShell.cs.txt").ReplaceLineEndings("\n"));
        Assert.Equal(manifest.GetProperty("source").GetString(), Convert.ToHexString(SHA256.HashData(source)));
        var bytes = Convert.FromBase64String(ShellTrace.Read($"LegacyShell{role}.dll.b64"));
        Assert.Equal(manifest.GetProperty(role).GetProperty("sha256").GetString(), Convert.ToHexString(SHA256.HashData(bytes)));
        return bytes;
    }

    [Fact]
    public Task E_SourceAndBinary() => WorkspaceTabsTests.Sta(async () =>
    {
        using var copy = new CompatibilityProject("E");
        using var image = new CompatibilityProject("C");
        File.Copy(Path.Combine(image.Root, "game/bg.png"), Path.Combine(copy.Root, "game/bg.png"));
        var window = PlayerTests.CreateWindow(await copy.LoadAsync());
        var trace = new ShellTrace("E");
        try
        {
            using var compiler = new CSharpPluginCompiler();
            Exercise(trace, window, copy.Root, context =>
                compiler.Execute("LegacyShell.cs", ShellTrace.Read("LegacyShell.cs.txt"), context));
            var references = new List<WeakReference>();
            var controls = new List<WeakReference>();
            var views = new List<WeakReference>();
            var owners = new List<WeakReference>();
            var types = new List<WeakReference>();
            var roots = new List<string> { "cycle\tcontexts\tstock\tviews\towners\tWpfTypeKeys" };
            for (int cycle = 1; cycle <= 10; cycle++)
            {
                // The same plugin without its derived WPF view is the control.
                controls.Add(ExecuteBinary(null, window, copy.Root, null, null));
                references.Add(ExecuteBinary(cycle == 1 ? trace : null, window, copy.Root, views, owners, types));
                if (cycle is 1 or 5 or 10)
                {
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    for (int i = 0; i < 10; i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }
                    if (Environment.GetEnvironmentVariable("KNE_PHASE4_TIMINGS") is { Length: > 0 })
                        roots.Add($"{cycle}\t{references.Count(r => r.IsAlive)}\t{controls.Count(r => r.IsAlive)}\t{views.Count(r => r.IsAlive)}\t{owners.Count(r => r.IsAlive)}\t{CountWpfKeys(types)}");
                    trace.Record("unload", new { cycle, Contexts = references.Count(r => r.IsAlive),
                        WithoutCustomView = controls.Count(r => r.IsAlive), Views = views.Count(r => r.IsAlive),
                        Owners = owners.Count(r => r.IsAlive) });
                }
            }
            if (Environment.GetEnvironmentVariable("KNE_PHASE4_TIMINGS") is { Length: > 0 } directory)
            {
                using var output = new StreamWriter(new FileStream(Path.Combine(directory, "plugin-roots.tsv"), FileMode.CreateNew));
                foreach (var row in roots) output.WriteLine(row);
            }
        }
        finally { await window.CloseForProjectDeletionAsync(); }
        trace.Verify();
    });

    // Optional .NET 11 diagnostic only. Inspect the existing keys after GC.
    // Calling FromSystemType would itself register a type and invalidate the probe.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static string CountWpfKeys(List<WeakReference> types)
    {
        var field = typeof(System.Windows.DependencyObjectType).GetField("DTypeFromCLRType",
            BindingFlags.Static | BindingFlags.NonPublic);
        if (field?.GetValue(null) is not System.Collections.IDictionary entries) return "unknown";
        return types.Count(reference => reference.Target is Type type && entries.Contains(type))
            .ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    // Keep delegates and WPF controls off the GC caller's stack. A DLL loaded
    // against another copy of IKnePlugin would fail the cast before execution.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ExecuteBinary(ShellTrace? trace, GameWindow window, string root,
        List<WeakReference>? views, List<WeakReference>? owners, List<WeakReference>? types = null)
    {
        var loader = new AssemblyLoadContext("shell-42cfe57", isCollectible: true);
        try
        {
            using var stream = new MemoryStream(Binary("KNE"));
            var assembly = loader.LoadFromStream(stream);
            Assert.Contains(assembly.GetReferencedAssemblies(), reference => reference.Name == "KNE");
            var plugin = Assert.IsAssignableFrom<IKnePlugin>(assembly.CreateInstance("LegacyShell"));
            Exercise(trace, window, root, plugin.Execute, views, owners, createView: views != null);
            types?.Add(new WeakReference(assembly.GetType("LegacyShell+View", throwOnError: true)));
            return new WeakReference(loader);
        }
        finally { loader.Unload(); }
    }

    private static void Exercise(ShellTrace? trace, GameWindow window, string root, Action<IPluginContext> run,
        List<WeakReference>? views = null, List<WeakReference>? owners = null, bool createView = true)
    {
        foreach (bool editor in new[] { true, false })
        {
            using var api = new PluginApi(root, editor) { Engine = editor ? null : window };
            owners?.Add(new WeakReference(api));
            var context = new Context(api);
            run(context);
            Assert.Equal("shell", context.Get("id"));
            Assert.Throws<NotSupportedException>(() => ((IPluginContext)context).InvokeLua("probe", "{}"));
            if (editor)
            {
                var tab = Assert.Single(api.tabs);
                var view = Assert.IsType<Image>(tab.Create());
                Assert.NotSame(view, tab.Create());
                var graph = new VisualScript();
                VisualScript? replaced = null;
                Assert.Single(api.commands).Execute(new(root, () => graph, value => replaced = value));
                Assert.Same(graph, replaced);
                trace?.Record("tab", new { tab.Id, Width = ((BitmapSource)view.Source).PixelWidth, Graph = replaced != null });
            }
            else if (createView)
            {
                var screen = Assert.Single(api.screens);
                var view = Assert.IsAssignableFrom<TextBlock>(screen.Create(default));
                views?.Add(new WeakReference(view));
                Assert.True(view.Dispatcher.CheckAccess());
                foreach (string value in new[] { "one", "two" })
                {
                    ((IPluginScreenView)view).UpdateState(JsonSerializer.SerializeToElement(new { value }));
                    Assert.Equal(value, view.Text);
                    trace?.Record("screen", new { screen.Id, view.Text, Width = ((BitmapSource)view.Tag).PixelWidth });
                }
            }

            var marker = new PluginInput("probe", "");
            Assert.False(api.Input(marker));
            Assert.True(api.Input(new("key", "F3")));
            Assert.False(api.Input(new("key", "Space")));
            api.Dispose();
            Assert.True(marker.Handled);
            Assert.Null(api.Engine);
            Assert.Empty(api.tabs);
            Assert.Empty(api.screens);
            Assert.False(api.HasInputListeners);
            Assert.Throws<ObjectDisposedException>(() => api.Input(marker));
            trace?.Record("dispose", new { editor, marker.Handled, api.HasInputListeners });
        }
    }

    private sealed class Context(PluginApi api) : IPluginContext
    {
        private readonly Dictionary<string, object?> values = [];
        public PluginApi Api => api;
        public string ProjectDirectory => api.ProjectDirectory;
        public CancellationToken CancellationToken => CancellationToken.None;
        public object? Get(string name) => values.GetValueOrDefault(name);
        public void Set(string name, object? value) => values[name] = value;
        public void Log(string message) { }
    }
}
