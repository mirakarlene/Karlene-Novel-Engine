// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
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
            var old = LoadLegacyPlugin(loader, "KNE", "PathSafetyContract");
            var plugin = Assert.IsAssignableFrom<IKnePlugin>(old.CreateInstance("LegacyPaths"));
            plugin.Execute(context);
            Assert.Equal(Path.Combine(copy.Root, "scene.krl"), context.Get("legacy"));

            // A compiled reference needs the forwarder. Compiling the same source
            // again also requires metadata from the assembly defining PathSafety.
            context.Set("legacy", null);
            using var compiler = new CSharpPluginCompiler();
            compiler.Execute("LegacyPaths.cs", ReadContract("PathSafetyContract", "LegacyPaths.cs.txt"), context);
            Assert.Equal(Path.Combine(copy.Root, "scene.krl"), context.Get("legacy"));
        }
        finally { loader.Unload(); }
    }

    [Fact]
    public void Syntax_OldBinaryAndRecompiledPluginUseTheSameApi()
    {
        using var copy = new CompatibilityProject("E");
        using var api = new PluginApi(copy.Root, isEditor: true);
        var context = new ContractContext(api, copy.Root);
        var loader = new AssemblyLoadContext("KNE-231b083", isCollectible: true);
        try
        {
            Type[] moved = [typeof(LuaSource), typeof(LuaFunctionDeclaration), typeof(LuaSyntax), typeof(LuaTokenKind), typeof(LuaToken),
                typeof(LuaIndentation), typeof(InlineText), typeof(InlineTextRun),
                typeof(InlineTextDocument), typeof(InlineTextValue), typeof(InlineTextPause)];
            var forwarded = typeof(IKnePlugin).Assembly.GetForwardedTypes();
            Assert.All(moved, type =>
            {
                Assert.Equal("KNE.Scripting.Syntax", type.Assembly.GetName().Name);
                Assert.Contains(type, forwarded);
            });
            var old = LoadLegacyPlugin(loader, "KNE", "SyntaxContract");
            Assert.IsAssignableFrom<IKnePlugin>(old.CreateInstance("LegacySyntax")).Execute(context);
            Assert.Equal("main:{b}Hello{/b}", context.Get("syntax"));
            context.Set("syntax", null);
            using var compiler = new CSharpPluginCompiler();
            compiler.Execute("LegacySyntax.cs", ReadContract("SyntaxContract", "LegacySyntax.cs.txt"), context);
            Assert.Equal("main:{b}Hello{/b}", context.Get("syntax"));
        }
        finally { loader.Unload(); }
    }

    [Fact]
    public void Projects_OldBinaryAndRecompiledPluginUseTheSameConfiguration()
    {
        using var copy = new CompatibilityProject("E");
        using var api = new PluginApi(copy.Root, isEditor: true);
        var context = new ContractContext(api, copy.Root);
        var loader = new AssemblyLoadContext("KNE-a6dfaf3", isCollectible: true);
        try
        {
            Type[] moved = [typeof(ProjectConfiguration), typeof(ProjectAuthoringMode), typeof(ProjectMetadata),
                typeof(GameInfo), typeof(EntryPoints)];
            var forwarded = typeof(IKnePlugin).Assembly.GetForwardedTypes();
            Assert.All(moved, type =>
            {
                Assert.Equal("KNE.Projects", type.Assembly.GetName().Name);
                Assert.Contains(type, forwarded);
            });
            var old = LoadLegacyPlugin(loader, "KNE", "ProjectsContract");
            Assert.IsAssignableFrom<IKnePlugin>(old.CreateInstance("LegacyProjects")).Execute(context);
            Assert.Equal("Project:Title:start.krl", context.Get("projects"));

            context.Set("projects", null);
            using var compiler = new CSharpPluginCompiler();
            compiler.Execute("LegacyProjects.cs", ReadContract("ProjectsContract", "LegacyProjects.cs.txt"), context);
            Assert.Equal("Project:Title:start.krl", context.Get("projects"));
        }
        finally { loader.Unload(); }
    }

    [Fact]
    public void Assets_OldBinaryAndRecompiledPluginResolveTheSameFile()
    {
        using var copy = new CompatibilityProject("E");
        string expected = Path.Combine(copy.Root, "icon.png");
        File.WriteAllBytes(expected, []);
        using var api = new PluginApi(copy.Root, isEditor: true);
        var context = new ContractContext(api, copy.Root);
        var loader = new AssemblyLoadContext("KNE-3bbb5fa", isCollectible: true);
        try
        {
            Assert.Equal("KNE.Assets", typeof(ResourcePaths).Assembly.GetName().Name);
            Assert.Contains(typeof(ResourcePaths), typeof(IKnePlugin).Assembly.GetForwardedTypes());
            var old = LoadLegacyPlugin(loader, "KNE", "AssetsContract");
            Assert.IsAssignableFrom<IKnePlugin>(old.CreateInstance("LegacyAssets")).Execute(context);
            Assert.Equal(expected, context.Get("asset"));

            context.Set("asset", null);
            using var compiler = new CSharpPluginCompiler();
            compiler.Execute("LegacyAssets.cs", ReadContract("AssetsContract", "LegacyAssets.cs.txt"), context);
            Assert.Equal(expected, context.Get("asset"));
        }
        finally { loader.Unload(); }
    }

    [Fact]
    public void Graph_OriginalEnumNumbersNamesAndJsonSurviveTheMove()
    {
        var host = typeof(VisualScript).Assembly;
        var forwarded = host.GetForwardedTypes();
        Type[] types = [typeof(ScriptNodeKind), typeof(ScriptEndAction), typeof(ScriptValueKind), typeof(ScriptComparison)];
        var actual = new List<string>();
        foreach (var type in types)
        {
            Assert.Equal("KNE.Scripting.Graph", type.Assembly.GetName().Name);
            Assert.Contains(type, forwarded);
            Assert.Same(type, host.GetType("KNE." + type.Name, throwOnError: true));
            Assert.Equal(typeof(int), Enum.GetUnderlyingType(type));
            foreach (string name in Enum.GetNames(type))
            {
                var value = Enum.Parse(type, name);
                string json = JsonSerializer.Serialize(value, type, VisualScript.JsonOptions);
                Assert.Equal($"\"{name}\"", json);
                Assert.Equal(value, JsonSerializer.Deserialize(json, type, VisualScript.JsonOptions));
                actual.Add(FormattableString.Invariant($"{type.Name}\t{name}\t{(int)value}"));
            }
        }

        // Captured from the pre-move KNE.dll metadata. Never derive the expected values
        // from the new assembly: an accidental renumbering would update both sides.
        var expected = ReadContract("GraphContract", "Enums-678a82d.tsv").ReplaceLineEndings("\n").TrimEnd().Split('\n');
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Graph_OldBinaryAndSourceUseTypedNodeProperties()
    {
        using var copy = new CompatibilityProject("E");
        using var api = new PluginApi(copy.Root, isEditor: true);
        var context = new ContractContext(api, copy.Root);
        var loader = new AssemblyLoadContext("KNE-b90ad87", isCollectible: true);
        try
        {
            var old = LoadLegacyPlugin(loader, "KNE", "GraphContract");
            Assert.IsAssignableFrom<IKnePlugin>(old.CreateInstance("LegacyGraph")).Execute(context);
            Assert.Equal("End:Boolean:NotEqual:Menu", context.Get("graph"));
            context.Set("graph", null);
            using var compiler = new CSharpPluginCompiler();
            compiler.Execute("LegacyGraph.cs", ReadContract("GraphContract", "LegacyGraph.cs.txt"), context);
            Assert.Equal("End:Boolean:NotEqual:Menu", context.Get("graph"));
        }
        finally { loader.Unload(); }
    }

    [Fact]
    public void Graph_OldBinaryAndSourceUseCommandSettings()
    {
        using var copy = new CompatibilityProject("E");
        using var api = new PluginApi(copy.Root, isEditor: true);
        var context = new ContractContext(api, copy.Root);
        var loader = new AssemblyLoadContext("KNE-273cfcb", isCollectible: true);
        try
        {
            var old = LoadLegacyPlugin(loader, "KNE", "SettingsContract");
            Assert.IsAssignableFrom<IKnePlugin>(old.CreateInstance("LegacySettings")).Execute(context);
            Assert.Equal("Ada:ok:Name:524:source:AboveCenter:demo", context.Get("settings"));
            context.Set("settings", null);
            using var compiler = new CSharpPluginCompiler();
            compiler.Execute("LegacySettings.cs", ReadContract("SettingsContract", "LegacySettings.cs.txt"), context);
            Assert.Equal("Ada:ok:Name:524:source:AboveCenter:demo", context.Get("settings"));
        }
        finally { loader.Unload(); }
    }

    [Fact]
    public void Graph_OldBinaryAndSourceUseCompilerAndChoiceRequest()
    {
        using var copy = new CompatibilityProject("E");
        using var api = new PluginApi(copy.Root, isEditor: true);
        var context = new ContractContext(api, copy.Root);
        var loader = new AssemblyLoadContext("KNE-b819f0f", isCollectible: true);
        try
        {
            const string expected = "Ada:ChoiceRequestOption:LogicCompiler:42";
            var old = LoadLegacyPlugin(loader, "KNE", "CompilerContract");
            Assert.IsAssignableFrom<IKnePlugin>(old.CreateInstance("LegacyCompiler")).Execute(context);
            Assert.Equal(expected, context.Get("compiler"));
            context.Set("compiler", null);
            using var compiler = new CSharpPluginCompiler();
            compiler.Execute("LegacyCompiler.cs", ReadContract("CompilerContract", "LegacyCompiler.cs.txt"), context);
            Assert.Equal(expected, context.Get("compiler"));
        }
        finally { loader.Unload(); }
    }

    [Fact]
    public void Graph_OldBinaryAndSourceUseShaderParameters()
    {
        using var copy = new CompatibilityProject("E");
        using var api = new PluginApi(copy.Root, isEditor: true);
        var context = new ContractContext(api, copy.Root);
        var loader = new AssemblyLoadContext("KNE-367bc21", isCollectible: true);
        try
        {
            var old = LoadLegacyPlugin(loader, "KNE", "ShaderContract");
            Assert.IsAssignableFrom<IKnePlugin>(old.CreateInstance("LegacyShader")).Execute(context);
            Assert.Equal("scene:0:True", context.Get("shader"));
            context.Set("shader", null);
            using var compiler = new CSharpPluginCompiler();
            compiler.Execute("LegacyShader.cs", ReadContract("ShaderContract", "LegacyShader.cs.txt"), context);
            Assert.Equal("scene:0:True", context.Get("shader"));
        }
        finally { loader.Unload(); }
    }

    [Fact]
    public void Session_OldBinaryAndRecompiledSourceUseContracts()
    {
        var contracts = typeof(StoryAction).Assembly;
        Assert.Equal("KNE.Runtime.Contracts", contracts.GetName().Name);
        Assert.Same(contracts, typeof(FrameIdentity).Assembly);
        var host = typeof(IGameSession).Assembly;
        Assert.Same(typeof(StoryAction), host.GetType("KNE.StoryAction", true));
        Assert.Same(typeof(FrameIdentity), host.GetType("KNE.FrameIdentity", true));
        using var copy = new CompatibilityProject("E");
        using var api = new PluginApi(copy.Root, isEditor: true);
        var context = new ContractContext(api, copy.Root);
        var loader = new AssemblyLoadContext("KNE-6ab286b", isCollectible: true);
        try
        {
            var old = LoadLegacyPlugin(loader, "KNE", "SessionContract");
            Assert.IsAssignableFrom<IKnePlugin>(old.CreateInstance("LegacySession")).Execute(context);
            Assert.Equal("choose:2:answer:5", context.Get("session"));
            context.Set("session", null);
            using var compiler = new CSharpPluginCompiler();
            compiler.Execute("LegacySession.cs", ReadContract("SessionContract", "LegacySession.cs.txt"), context);
            Assert.Equal("choose:2:answer:5", context.Get("session"));
        }
        finally { loader.Unload(); }
    }

    internal static string ReadContract(string contract, string name)
    {
        using var reader = new StreamReader(typeof(PluginTests).Assembly.GetManifestResourceStream(contract + "." + name)!);
        return reader.ReadToEnd();
    }

    internal static System.Reflection.Assembly LoadLegacyPlugin(AssemblyLoadContext loader, string host, string contract)
    {
        using var stream = new MemoryStream(Convert.FromBase64String(ReadContract(contract, $"Legacy{host}.dll.b64")));
        var assembly = loader.LoadFromStream(stream);
        var names = assembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();
        Assert.Contains(host, names);
        Assert.DoesNotContain("KNE.Runtime.Contracts", names);
        Assert.DoesNotContain("KNE.Core", names);
        Assert.DoesNotContain("KNE.Scripting.Syntax", names);
        Assert.DoesNotContain("KNE.Projects", names);
        Assert.DoesNotContain("KNE.Assets", names);
        Assert.DoesNotContain("KNE.Scripting.Graph", names);
        Assert.DoesNotContain("KNE.Scripting.Compiler", names);
        Assert.DoesNotContain("KNE.Analysis", names);
        Assert.DoesNotContain("KNE.Shaders.Compiler", names);
        return assembly;
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void XamlLookupDoesNotRootRetiredPlugin(bool failConstruction, bool promote)
    {
        using var copy = new CompatibilityProject("E");
        var references = ResolveDuringLoad(copy.Root, failConstruction, promote);
        // A short collection can run before WPF resumes rendering. It does
        // not collect a long-lived plugin promoted during the editing session.
        if (promote)
        {
            GC.Collect(0);
            GC.WaitForPendingFinalizers();
        }
        ResolveFrameworkType();
        for (int attempt = 0; attempt < 10 && references.Any(r => r.IsAlive); attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.All(references, reference => Assert.False(reference.IsAlive, reference.Target?.ToString()));
    }

    internal static void ResolveFrameworkType()
    {
        // WPF can finish resolving a template after the old editor bindings
        // have been detached, before the next collection.
        var schema = new System.Xaml.XamlSchemaContext();
        var name = new System.Xaml.Schema.XamlTypeName("clr-namespace:System;assembly=System.Private.CoreLib", "String");
        Assert.Equal(typeof(string), schema.GetXamlType(name)?.UnderlyingType);
    }

    // Force the same public CLR namespace lookup as a late WPF template.
    // The target is a framework type, never a type defined by the plugin.
    // Both the loaded assembly and its context must be collectible.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] ResolveDuringLoad(string root, bool failConstruction, bool promote)
    {
        const string source = """
            using System;
            using System.Xaml;
            using System.Xaml.Schema;
            using KNE;
            public sealed class LookupPlugin : IKnePlugin
            {
                public LookupPlugin()
                {
                    var schema = new XamlSchemaContext();
                    var name = new XamlTypeName("clr-namespace:System;assembly=System.Private.CoreLib", "String");
                    if (schema.GetXamlType(name)?.UnderlyingType != typeof(string)) throw new Exception("lookup");
                    // failure
                }
                public void Execute(IPluginContext context) => context.Set("executed", true);
            }
            """;
        using var api = new PluginApi(root, isEditor: true);
        using var compiler = new CSharpPluginCompiler();
        var context = new ContractContext(api, root);
        WeakReference[]? references = null;
        int thread = Environment.CurrentManagedThreadId;
        void Observe(object? sender, AssemblyLoadEventArgs args)
        {
            if (Environment.CurrentManagedThreadId != thread) return;
            var assembly = args.LoadedAssembly;
            if (assembly.IsCollectible && assembly.GetName().Name!.StartsWith("KnePlugin_", StringComparison.Ordinal))
                references = [new(assembly), new(AssemblyLoadContext.GetLoadContext(assembly))];
        }

        AppDomain.CurrentDomain.AssemblyLoad += Observe;
        try
        {
            if (failConstruction)
            {
                var error = Assert.Throws<PluginSourceException>(() => compiler.Execute("lookup.cs",
                    source.Replace("// failure", "throw new Exception(\"constructor failed\");"), context));
                Assert.Contains("constructor failed", error.Message);
            }
            else
            {
                compiler.Execute("lookup.cs", source, context);
                Assert.Equal(true, context.Get("executed"));
                if (promote) GC.Collect();
            }
            return Assert.IsType<WeakReference[]>(references);
        }
        finally { AppDomain.CurrentDomain.AssemblyLoad -= Observe; }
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
