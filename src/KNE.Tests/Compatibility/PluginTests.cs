// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Windows.Controls;
using Xunit;

namespace KNE.Tests.Compatibility;

public sealed class PluginTests
{
    [Fact]
    public Task E_ManifestVersionAndHostSpecificControls() => WorkspaceTabsTests.Sta(async () =>
    {
        using var copy = new CompatibilityProject("E");
        string manifest = Path.Combine(copy.Root, "plugins", "ui.kneplugin.json");
        var metadata = PluginMetadata.ReadManifest(manifest);
        Assert.Equal(1, metadata.ApiVersion);
        Assert.Equal("1.0.0", metadata.Version);
        var window = new GameWindow(await copy.LoadAsync());
        try
        {
            using var editor = new PluginHost(copy.Root, true, new object(), PluginSandbox.Trusted);
            editor.Load(() => new EditorPluginContext(editor.Api));
            Assert.Empty(editor.Api.screens);
            Assert.Equal("editor", Assert.IsType<TextBlock>(Assert.Single(editor.Api.tabs).Create()).Text);
            using var player = new PluginHost(copy.Root, false, window, PluginSandbox.Trusted);
            player.Load(() => new EditorPluginContext(player.Api));
            Assert.Empty(player.Api.tabs);
            Assert.Equal("player", Assert.IsType<TextBlock>(Assert.Single(player.Api.screens).Create(default)).Text);
            using var restricted = new PluginHost(copy.Root, true, new object(), PluginSandbox.Strict);
            restricted.Load(() => new EditorPluginContext(restricted.Api));
            Assert.Empty(restricted.Api.tabs);
        }
        finally { await window.CloseForProjectDeletionAsync(); }

        File.WriteAllText(manifest, System.Text.Json.JsonSerializer.Serialize(metadata with { ApiVersion = 999 }));
        var error = Assert.Throws<InvalidDataException>(() => PluginMetadata.ReadManifest(manifest));
        Assert.Contains("Неподдерживаемая версия API", error.Message);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task E_WorkerHonorsPluginSwitch(bool enabled)
    {
        using var copy = new CompatibilityProject("E");
        await using var session = new ProcessGameSession(await copy.LoadAsync(), _ => { }, pluginsEnabled: enabled);
        await session.StartAsync();
        Assert.Equal(enabled ? "player-v1" : "blocked", session.Story.Text);
        Assert.Equal(enabled, (await session.GetCheckpointAsync()).State.TryGetProperty("contract", out _));
    }

    [Fact]
    public void PathSafety_PluginCompiledBeforeMoveAndRecompiledSourceUseSameApi()
    {
        using var copy = new CompatibilityProject("E");
        using var api = new PluginApi(copy.Root, isEditor: true);
        var context = new ContractContext(api, copy.Root);
        var loader = new AssemblyLoadContext("KNE-ba7240a", isCollectible: true);
        try
        {
            Assert.Equal("KNE.Core", typeof(PathSafety).Assembly.GetName().Name);
            Assert.Contains(typeof(PathSafety), typeof(IKnePlugin).Assembly.GetForwardedTypes());
            var old = LoadLegacyPaths(loader, "KNE");
            var plugin = Assert.IsAssignableFrom<IKnePlugin>(old.CreateInstance("LegacyPaths"));
            plugin.Execute(context);
            Assert.Equal(Path.Combine(copy.Root, "scene.krl"), context.Get("legacy"));

            // A compiled reference needs the forwarder. Compiling the same source
            // again also requires metadata from the assembly defining PathSafety.
            context.Set("legacy", null);
            using var compiler = new CSharpPluginCompiler();
            compiler.Execute("LegacyPaths.cs", ReadContract("LegacyPaths.cs.txt"), context);
            Assert.Equal(Path.Combine(copy.Root, "scene.krl"), context.Get("legacy"));
        }
        finally { loader.Unload(); }
    }

    private static string ReadContract(string name)
    {
        using var reader = new StreamReader(typeof(PluginTests).Assembly.GetManifestResourceStream("PathSafetyContract." + name)!);
        return reader.ReadToEnd();
    }

    internal static System.Reflection.Assembly LoadLegacyPaths(AssemblyLoadContext loader, string host)
    {
        using var stream = new MemoryStream(Convert.FromBase64String(ReadContract($"Legacy{host}.dll.b64")));
        var assembly = loader.LoadFromStream(stream);
        var names = assembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();
        Assert.Contains(host, names);
        Assert.DoesNotContain("KNE.Core", names);
        return assembly;
    }

    [Fact]
    public void E_OldBinaryLoadsAgainstCurrentHostAndUnloads()
    {
        using var copy = new CompatibilityProject("E");
        var reference = ExecuteBinary(copy.Root);
        for (int attempt = 0; reference.IsAlive && attempt < 10; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.False(reference.IsAlive);
    }

    // Only the test host loads this fixed assembly. Keep plugin references off the caller's stack
    // so the GC can actually collect the context after Unload().
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ExecuteBinary(string root)
    {
        var loader = new AssemblyLoadContext("KNE-aee0101", isCollectible: true);
        try
        {
            using var stream = new MemoryStream(Convert.FromBase64String(CompatibilityProject.Baseline("Contract.dll.b64")));
            var assembly = loader.LoadFromStream(stream);
            var plugin = Assert.IsAssignableFrom<IKnePlugin>(assembly.CreateInstance("Contract"));
            foreach (bool editor in new[] { false, true })
            {
                using var api = new PluginApi(root, isEditor: editor);
                var context = new ContractContext(api, root);
                plugin.Execute(context);
                Assert.Equal(editor ? "editor-v1" : "player-v1", context.Get("contract"));
            }
            return new WeakReference(loader);
        }
        finally { loader.Unload(); }
    }

    private sealed class ContractContext(PluginApi api, string root) : IPluginContext
    {
        private readonly Dictionary<string, object?> state = [];
        public PluginApi Api => api;
        public string ProjectDirectory => root;
        public CancellationToken CancellationToken => CancellationToken.None;
        public object? Get(string name) => state.GetValueOrDefault(name);
        public void Set(string name, object? value) => state[name] = value;
        public void Log(string message) { }
    }
}
