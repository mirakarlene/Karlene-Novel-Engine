// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using KNE.Plugins.Sdk.Lidara;
using Lidara.UI.Core;
using Xunit;

namespace KNE.Plugins.Sdk.Tests;

public sealed class ContractTests : IFrameReceiver
{
    private const string Data = """
        {"apiVersion":2,"id":"demo","source":"demo.lua","roles":["Editor"],"permissions":["UserInterface"],
         "contributions":[{"id":"info","kind":"EditorTab","view":"Declarative"}]}
        """;

    private static ExtensionManifest Parse(string json) => ExtensionManifest.Parse(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void DataOnlyContractDoesNotRequireUi()
    {
        var manifest = Parse(Data);
        Assert.Null(manifest.LidaraCoreVersion);
        Assert.Equal(ViewMode.Declarative, Assert.Single(manifest.Contributions).View);
        Assert.DoesNotContain(typeof(IExtension).Assembly.GetReferencedAssemblies(), a =>
            !a.Name!.StartsWith("System.", StringComparison.Ordinal));
        Assert.DoesNotContain(typeof(ILidaraViewProvider).Assembly.GetReferencedAssemblies(), a =>
            a.Name is not ("KNE.Plugins.Sdk" or "Lidara.UI.Core") && !a.Name!.StartsWith("System.", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("2", "1")]
    [InlineData("2", "3")]
    [InlineData("EditorTab", "EditorCommand")]
    [InlineData("Declarative", "None")]
    [InlineData("Declarative", "Lidara")]
    public void RejectsInconsistentManifest(string original, string replacement) =>
        Assert.Throws<InvalidDataException>(() => Parse(Data.Replace(original, replacement)));

    [Fact]
    public void RejectsMissingDuplicateOrUnknownDeclarations()
    {
        Assert.Throws<InvalidDataException>(() => Parse(Data.Replace("\"apiVersion\":2,", "")));
        Assert.Throws<JsonException>(() => Parse(Data.Replace("2,", "2,\"apiVersion\":1,")));
        Assert.Throws<JsonException>(() => Parse(Data.Replace("EditorTab", "LegacyControl")));
        Assert.Throws<InvalidDataException>(() => ExtensionManifest.Parse(new byte[65537]));
        var manifest = Parse(Data);
        Assert.Throws<InvalidDataException>(() => (manifest with
            { Contributions = [.. manifest.Contributions, .. manifest.Contributions] }).Validate());
        Assert.Throws<InvalidDataException>(() => (manifest with { LidaraCoreVersion = "1.0.0.0" }).Validate());
    }

    private static ExtensionManifest Sample => new(2, "sample", "Sample.cs",
        [new("tab", ExtensionKind.EditorTab, ViewMode.Lidara),
         new("screen", ExtensionKind.GameScreen, ViewMode.Declarative)],
        LidaraViews.CoreVersion.ToString())
    {
        Roles = [ExtensionRole.Editor, ExtensionRole.Player],
        Permissions = [ExtensionPermission.UserInterface, ExtensionPermission.ExecuteCode]
    };

    [Fact]
    public void ComponentVersionAndSurfaceAreCheckedBeforeCallingPlugin()
    {
        var manifest = ExtensionManifest.Parse(Sample.ToUtf8());
        Assert.Equal(Sample.Contributions.ToArray(), manifest.Contributions.ToArray());
        LidaraViews.CheckCompatibility(manifest);
        Assert.Throws<NotSupportedException>(() => LidaraViews.CheckCompatibility(
            manifest with { LidaraCoreVersion = "999.0.0.0" }));
        Assert.Throws<InvalidDataException>(() => (manifest with { LidaraCoreVersion = "0.5" }).Validate());
        Assert.Throws<InvalidDataException>(() => (manifest with { Source = "sample.lua" }).Validate());
        using var provider = new UnexpectedProvider();
        Assert.Throws<InvalidOperationException>(() => LidaraViews.Create(manifest, ExtensionKind.GameScreen,
            provider, Request("tab")));
        Assert.Throws<InvalidOperationException>(() => LidaraViews.Create(manifest, ExtensionKind.GameScreen,
            provider, Request("screen")));
    }

    [Fact]
    public void ManifestAloneCannotAuthorizeADifferentCompiledVersion()
    {
        LidaraViews.CheckCompatibility(Sample);
        var wrong = new AssemblyName("Lidara.UI.Core, Version=999.0.0.0");
        var current = typeof(UiElement).Assembly.GetName();
        Assert.Throws<NotSupportedException>(() => LidaraViews.CheckReferences([]));
        Assert.Throws<NotSupportedException>(() => LidaraViews.CheckReferences([wrong]));
        Assert.Throws<NotSupportedException>(() => LidaraViews.CheckReferences([current, wrong]));
    }

    private sealed class UnexpectedProvider : ILidaraViewProvider
    {
        public UiElement CreateView(ExtensionEvent request) => throw new NotSupportedException();
        public ValueTask<JsonElement> InvokeAsync(ExtensionEvent message, CancellationToken token) =>
            throw new NotSupportedException();
        public void Dispose() { }
    }

    private static ExtensionEvent Request(string id)
    {
        using var document = JsonDocument.Parse("\"текст\"");
        return new(id, "show", document.RootElement);
    }

    void IFrameReceiver.Receive(UiFrame frame) { }

    [Fact]
    public void RepeatedComponentUnloadWithLiveRootAndRetainedData()
    {
        using var root = new UiRoot(this);
        var retained = new List<ImmutableArray<ViewItem>>();
        var references = new List<WeakReference>();
        for (int cycle = 1; cycle <= 10; cycle++)
        {
            references.AddRange(LoadOnce(root, retained));
            if (cycle is not (1 or 5 or 10)) continue;
            for (int attempt = 0; attempt < 10 && references.Any(r => r.IsAlive); attempt++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            Assert.Equal(cycle, root.Statistics.Detached);
            Assert.All(references, reference => Assert.False(reference.IsAlive, reference.Target?.ToString()));
            Assert.All(retained, items => Assert.Equal("текст", Assert.Single(items).Text));
        }
        GC.KeepAlive(root);
    }

    // Only the SDK and UI.Core are shared with the host. A separate stack
    // frame keeps temporary provider, type and element references out of GC checks.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] LoadOnce(UiRoot root, List<ImmutableArray<ViewItem>> retained)
    {
        var manifest = Sample;
        LidaraViews.CheckCompatibility(manifest);
        var context = new AssemblyLoadContext("sdk-v2-sample", isCollectible: true);
        try
        {
            using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "KNE.Plugins.Sample.dll"));
            var assembly = context.LoadFromStream(stream);
            LidaraViews.CheckReferences(assembly.GetReferencedAssemblies());
            using var provider = (ILidaraViewProvider)assembly.CreateInstance("Sample.Extension")!;
            retained.Add(((IDeclarativeViewProvider)provider).Describe(Request("screen")));
            var request = Request("tab");
            var element = LidaraViews.Create(manifest, ExtensionKind.EditorTab, provider, request);
            root.ReplaceDocument(element);
            Assert.True(root.TryPresent());
            UiComponent? instance = null;
            root.Visit((component, _) => instance = component);
            Assert.Same(assembly, instance!.GetType().Assembly);
            var token = root.DocumentLifetime;
            root.ReplaceDocument(null);
            Assert.True(token.IsCancellationRequested);
            Assert.False(instance.IsAttached);
            Assert.Equal(1, provider.InvokeAsync(request, default).GetAwaiter().GetResult().GetInt32());
            return [new(context), new(assembly), new(provider), new(element), new(instance), new(instance.GetType())];
        }
        finally { context.Unload(); }
    }
}
