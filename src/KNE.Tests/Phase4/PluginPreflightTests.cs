// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text;
using System.Text.Json;
using Xunit;

namespace KNE.Tests.Phase4;

public sealed class PluginPreflightTests
{
    private const string Source = "game/plugins/check.cs";
    private const string Manifest = "plugins/probe.kneplugin.json";
    private const string Code = """
        using KNE;
        [KnePluginContribution("tabs", 1)]
        public sealed class Probe : IKnePlugin
        {
            public void Execute(IPluginContext context) =>
                context.Api.RegisterTab(new PluginEditorTab("hello", "Hello", () => new System.Windows.Controls.Grid()));
        }
        """;

    [Fact]
    public void ReadAttributesWithoutExecutingThenRegisterOnceInCurrentShell()
    {
        using var files = new TempProject();
        string source = files.Write(Source, Code);
        var path = files.Write(Manifest, JsonSerializer.Serialize(new PluginManifest("ui", Source)));
        using var host = new PluginHost(files.ProjectPath, true, new object());
        var check = PluginMetadata.InspectProject(files.ProjectPath, path, host.Preflight, PluginShell.Portable);
        Assert.Equal(PluginAccess.Incompatible, check.Access);
        Assert.Equal(PluginRequirements.Wpf, check.Descriptor!.Requirements);
        Assert.Equal(1, check.Descriptor.Contributions["tabs"]);
        Assert.Null(check.Code);
        Assert.Empty(host.Api.tabs);
        Assert.False(host.InitializedPlugin);
        Assert.False(host.Manages(source));
        Assert.Equal(PluginAccess.Allowed, PluginMetadata.InspectProject(files.ProjectPath, path, host.Preflight, PluginShell.LegacyWpf).Access);
        Assert.Empty(host.Api.tabs);
        host.Load(() => new EditorPluginContext(host.Api));
        Assert.Equal("hello", Assert.Single(host.Api.tabs).Id);
        Assert.Equal(Code, File.ReadAllText(source));
    }

    [Theory]
    [InlineData("cs")]
    [InlineData("lua")]
    public void ApplicationIdentityIsStableAndDoesNotDisclosePath(string extension)
    {
        using var files = new TempProject();
        string first = files.Write("one/plugin." + extension, extension == "cs" ? Code : "error('not executed')");
        string second = files.Write("two/plugin." + extension, File.ReadAllText(first));
        var reader = new PluginPreflight(PluginRole.Editor, true, false, false, []);
        PluginDescriptor View(string file) => PluginMetadata.Inspect(files.ProjectPath, file, null, reader, PluginShell.LegacyWpf).Descriptor!;
        var id = View(first).Id;
        Assert.StartsWith("local-", id);
        Assert.DoesNotContain(files.ProjectPath, id);
        Assert.Equal(id, View(first).Id);
        Assert.NotEqual(id, View(second).Id);
        var blocked = reader with { Disabled = [first] };
        Assert.Equal(PluginAccess.Disabled, PluginMetadata.Inspect(files.ProjectPath, first, null, blocked, PluginShell.Portable).Access);
    }

    [Theory]
    [InlineData(0, PluginRequirements.Unknown)]
    [InlineData(1, PluginRequirements.Wpf)]
    public void PermissionDoesNotChooseShellAndCountsAreDetached(int screens, PluginRequirements expected)
    {
        var counts = new Dictionary<string, int> { ["screens"] = screens, ["functions"] = 1 };
        var manifest = new PluginManifest("demo", "demo.lua")
        {
            Contributions = counts, MinimumKneVersion = "99.0.0",
            Permissions = screens == 0 ? PluginPermission.UserInterface : PluginPermission.None
        };
        var view = PluginPreflight.Describe("demo", PluginRole.Player, PluginDeclarations.FromManifest(manifest));
        counts.Clear();
        Assert.Equal(screens, view.Contributions["screens"]);
        Assert.Equal(expected, view.Requirements);
        Assert.False(view.MatchesEngine);
        Assert.True(view.Supports(PluginRole.Player, PluginShell.LegacyWpf));
        Assert.False(view.Supports(PluginRole.Player, PluginShell.Portable));
        Assert.False(view.Supports(PluginRole.Worker, PluginShell.LegacyWpf));
    }

    [Theory]
    [InlineData("sandbox")]
    [InlineData("disabled")]
    [InlineData("project")]
    [InlineData("network")]
    [InlineData("filesystem")]
    [InlineData("process")]
    public void DeniedBeforeParsingOrRegistration(string mode)
    {
        using var files = new TempProject();
        string source = files.Write(Source, "[KnePluginContribution(42)] class Broken {}");
        string path = files.Write(Manifest, JsonSerializer.Serialize(new PluginManifest("probe", Source)));
        var policy = new ProjectSecuritySettings
        {
            AllowPlugins = mode != "project", AllowNetwork = mode != "network",
            FileSystem = mode == "filesystem" ? "project" : "full"
        };
        string? saved = Environment.GetEnvironmentVariable(EngineLaunch.PluginsEnvironment);
        try
        {
            if (mode == "process") Environment.SetEnvironmentVariable(EngineLaunch.PluginsEnvironment, "1");
            using var host = new PluginHost(files.ProjectPath, true, new object(),
                mode == "sandbox" ? PluginSandbox.Strict : PluginSandbox.Trusted,
                mode == "disabled" ? [source] : [], policy);
            var expected = mode switch
            {
                "disabled" => PluginAccess.Disabled, "sandbox" => PluginAccess.Sandbox, _ => PluginAccess.Policy
            };
            var result = PluginMetadata.InspectProject(files.ProjectPath, path, host.Preflight, PluginShell.LegacyWpf);
            Assert.Equal(expected, result.Access);
            Assert.Null(result.Descriptor);
            Assert.Null(result.Code);
            void Load() => host.Load(() => throw new InvalidOperationException("unexpected compilation"));
            if (mode is "network" or "filesystem")
                Assert.Contains("запрещены политикой", Assert.Throws<PluginFailureException>(Load).Message);
            else Load();
            Assert.False(host.InitializedPlugin);
            Assert.Empty(host.Api.tabs);
        }
        finally
        {
            if (mode == "process") Environment.SetEnvironmentVariable(EngineLaunch.PluginsEnvironment, saved);
        }
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"Source":"game/plugins/check.cs"}""")]
    [InlineData("""{"Id":"x","Source":"game/plugins/check.cs","ApiVersion":2}""")]
    [InlineData("""{"Id":"x","Source":"../outside.lua"}""")]
    [InlineData("""{"Id":"x","Source":"game/plugins/check.dll"}""")]
    public void InvalidManifestHasSameCauseAndNoSideEffects(string json)
    {
        using var files = new TempProject();
        files.Write(Source, Code);
        string path = files.Write(Manifest, json);
        using var host = new PluginHost(files.ProjectPath, true, new object());
        var error = Assert.ThrowsAny<Exception>(() => PluginMetadata.InspectProject(files.ProjectPath, path, host.Preflight, PluginShell.LegacyWpf));
        var load = Assert.Throws<PluginFailureException>(() => host.Load(() => new EditorPluginContext(host.Api)));
        Assert.Equal(error.GetType(), load.InnerException!.GetType());
        Assert.Equal(path, load.SourcePath);
        Assert.Equal(json, File.ReadAllText(path));
        Assert.False(host.InitializedPlugin);
    }

    [Fact]
    public void MissingApiDefaultsToV1AndByteLimitAppliesBeforeParsing()
    {
        using var files = new TempProject();
        string source = files.Write("game/plugins/check.lua", "error('not executed')");
        string json = """{"Id":"probe","Source":"game/plugins/check.lua","Name":"Мой"}""";
        string path = files.Write(Manifest, json + new string(' ', 65536 - Encoding.UTF8.GetByteCount(json)));
        var reader = new PluginPreflight(PluginRole.Worker, true, false, false, []);
        var view = PluginMetadata.InspectProject(files.ProjectPath, path, reader, PluginShell.LegacyWpf);
        Assert.Equal(PluginAccess.Allowed, view.Access);
        Assert.Equal(PluginRole.Worker, view.Descriptor!.Role);
        File.AppendAllText(path, " ");
        Assert.Throws<InvalidDataException>(() => PluginMetadata.InspectProject(files.ProjectPath, path, reader, PluginShell.LegacyWpf));
        File.WriteAllText(path, json);
        using (var stream = File.OpenWrite(source)) stream.SetLength(8 * 1024 * 1024 + 1);
        Assert.Throws<InvalidDataException>(() => PluginMetadata.InspectProject(files.ProjectPath, path, reader, PluginShell.LegacyWpf));
    }

    [Theory]
    [InlineData(64, false)]
    [InlineData(65, false)]
    [InlineData(2, true)]
    public void ManifestLimitsAndDuplicateIdsAreIndependentOfSourceAliases(int count, bool duplicate)
    {
        using var files = new TempProject();
        files.Write(Source, Code);
        for (int i = 0; i < count; i++)
            files.Write($"plugins/{i:D2}.kneplugin.json", JsonSerializer.Serialize(
                new PluginManifest(duplicate ? "same" : $"p{i}", i == 0 ? Source : Source.ToUpperInvariant())));
        using var host = new PluginHost(files.ProjectPath, true, new object());
        void Load() => host.Load(() => new EditorPluginContext(host.Api));
        if (count > 64 || duplicate)
        {
            var error = Assert.Throws<PluginFailureException>(Load);
            Assert.Contains(duplicate ? "Повторный ID" : "64", error.Message);
        }
        else Load();
        // Limit is checked up front. A duplicate ID is encountered in file
        // order, after the first registration. Aliases never execute twice.
        Assert.Equal(count <= 64 ? 1 : 0, host.Api.tabs.Count);
    }

    [Fact]
    public void DeferredFailureKeepsOriginalCauseAndRegistrationScope()
    {
        using var files = new TempProject();
        files.Write(Manifest, JsonSerializer.Serialize(new PluginManifest("later", Source) { LoadOnDemand = true }));
        using var host = new PluginHost(files.ProjectPath, true, new object());
        host.Api.SourcePath = "outer";
        host.Load(() => throw new InvalidOperationException(), deferOptIn: true);
        Assert.False(host.InitializedPlugin);
        string source = files.Write(Source, "not valid C#");
        int calls = 0;
        IPluginContext Context()
        {
            calls++;
            Assert.True(host.LoadDeferred(source, Context));
            return new EditorPluginContext(host.Api);
        }
        var error = Assert.Throws<PluginFailureException>(() => host.LoadDeferred(source, Context));
        Assert.Equal(Source, error.SourcePath);
        Assert.Equal("outer", host.Api.SourcePath);
        File.WriteAllText(source, Code);
        Assert.Same(error, Assert.Throws<PluginFailureException>(() => host.LoadDeferred(source, Context)));
        Assert.Equal(1, calls);
        Assert.Empty(host.Api.tabs);
    }

    [Fact]
    public void VisualLuaTwinIsIdentifiedWithoutExecutingOrConvertingDuringInspection()
    {
        using var files = new TempProject();
        string source = files.Write("game/plugins/module.vlua", VisualLua.ParseSource("local value = 2").Serialize());
        string path = files.Write(Manifest, JsonSerializer.Serialize(new PluginManifest("visual", "game/plugins/module.lua")));
        using var host = new PluginHost(files.ProjectPath, true, new object(), PluginSandbox.Limited);
        var probe = PluginMetadata.InspectProject(files.ProjectPath, path, host.Preflight, PluginShell.LegacyWpf);
        Assert.Equal(File.ReadAllText(source), probe.Code);
        Assert.False(host.InitializedPlugin);
        host.Load(() => throw new InvalidOperationException());
        Assert.True(host.Manages(source));
        Assert.True(host.InitializedPlugin);
    }
}
