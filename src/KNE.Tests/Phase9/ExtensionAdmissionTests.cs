// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using System.IO;
using System.Text;
using KNE.Plugins.Sdk;
using Xunit;
using static KNE.Plugins.Sdk.ExtensionPermission;
using static KNE.Plugins.Sdk.ExtensionRole;

namespace KNE.Tests.Phase9;

public sealed class ExtensionAdmissionTests
{
    private static ExtensionManifest Module(string id = "demo", string source = "game/demo.lua") =>
        new(2, id, source, []) { Roles = [ExtensionRole.Editor, Worker] };

    private static string Write(TempProject files, ExtensionManifest data, string file = "plugins/demo.kneplugin.json") =>
        files.Write(file, Encoding.UTF8.GetString(data.ToUtf8()));

    private static ImmutableHashSet<ExtensionPermission> All(string file, string path, string id) =>
        [Blocks, UserInterface, FileSystem, Network, ExecuteCode, ReadGraph, EditGraph];

    [Fact]
    public void ReadGlobalFirstAndProjectByNameWithoutExecutingOrRegistering()
    {
        using var project = new TempProject();
        using var global = new TempProject();
        var csharp = Module("global", "code/test.cs") with
        {
            Permissions = [ExecuteCode, UserInterface, ReadGraph, EditGraph],
            Contributions = [new("cmd", ExtensionKind.EditorCommand)],
            LicenseFile = "license.txt", Name = "Global", Author = "Author"
        };
        var file = Write(global, csharp);
        var source = global.Write("plugins/code/test.cs", "not even C#");
        global.Write("plugins/license.txt", "MIT");
        Write(project, Module("z"), "plugins/z.kneplugin.json");
        Write(project, Module("a", "game/a.lua") with { ReadmeFile = "info.txt" }, "plugins/a.kneplugin.json");
        project.Write("plugins/info.txt", "Описание");
        project.Write("game/demo.lua", "error('not executed')");
        string twin = project.Write("game/a.vlua", "not a graph");
        using var host = new PluginHost(project.ProjectPath, true, new object(), PluginSandbox.Trusted);
        var calls = new List<string>();
        var plan = host.InspectV2([file], (manifest, path, id) =>
        {
            calls.Add(id);
            if (id == "global") { Assert.Equal(file, manifest); Assert.Equal(source, path); }
            return All(manifest, path, id);
        });
        Assert.Equal(["global"], calls);
        Assert.Equal(["global", "a", "z"], plan.Entries.Select(e => e.Manifest.Id));
        Assert.Equal("MIT", plan.Entries[0].License);
        Assert.Equal("Описание", plan.Entries[1].Readme);
        Assert.Equal(twin, plan.Entries[1].Source);
        File.WriteAllText(source, "changed");
        Assert.Equal(["not even C#", "not a graph", "error('not executed')"], plan.Entries.Select(e => e.Code));
        Assert.False(host.InitializedPlugin);
        Assert.False(host.Manages(source));
        Assert.Empty(host.Api.commands);
        Assert.Empty(host.EditorRequirements);
    }

    [Fact]
    public void OnlyDeclaredRoleContributionsAndExplicitGrants()
    {
        using var files = new TempProject();
        var manifest = Module() with
        {
            Roles = [ExtensionRole.Editor, Worker, ExtensionRole.Player], Permissions = [Blocks, UserInterface, ReadGraph, EditGraph], LoadOnDemand = true,
            Contributions = [new("block", ExtensionKind.Block), new("cmd", ExtensionKind.EditorCommand),
                new("screen", ExtensionKind.GameScreen, ViewMode.Declarative)]
        };
        Write(files, manifest);
        using var editor = new PluginHost(files.ProjectPath, true, new object());
        using var worker = new PluginHost(files.ProjectPath, false, new object());
        Assert.Throws<InvalidOperationException>(() => editor.InspectV2());
        Assert.Throws<InvalidOperationException>(() => worker.InspectV2(grants: (_, _, _) => [Blocks]));
        var deferred = Assert.Single(worker.InspectV2(grants: All).Entries);
        Assert.True(deferred.Deferred);
        Assert.Equal("block", Assert.Single(deferred.Contributions).Id);
        files.Write(manifest.Source, "return 1");
        var eager = Assert.Single(editor.InspectV2(grants: All).Entries);
        Assert.Equal("return 1", eager.Code);
        Assert.Equal(["block", "cmd"], eager.Contributions.Select(c => c.Id));
    }

    [Fact]
    public Task PlayerChecksCoreBeforeEvenDeferringAComponent() => WorkspaceTabsTests.Sta(async () =>
    {
        using var files = new TempProject();
        var window = Compatibility.PlayerTests.CreateWindow(await files.LoadAsync());
        try
        {
            Write(files, Module("screen", "game/s.cs") with
            {
                Roles = [ExtensionRole.Player], Permissions = [ExecuteCode, UserInterface], LoadOnDemand = true,
                LidaraCoreVersion = "0.5.0.0", Contributions = [new("s", ExtensionKind.GameScreen, ViewMode.Lidara)]
            });
            using var player = new PluginHost(files.ProjectPath, false, window, PluginSandbox.Trusted);
            Assert.Throws<InvalidOperationException>(() => player.InspectV2(grants: All));
            Assert.Throws<InvalidOperationException>(() => player.InspectV2(grants: All, lidaraCoreVersion: new(1,0,0,0)));
            var plan = player.InspectV2(grants: All, lidaraCoreVersion: new(0,5,0,0));
            Assert.True(Assert.Single(plan.Entries).Deferred);
            files.Write("game/s.cs", "not C#");
            Assert.Equal("not C#", plan.PrepareDeferred("screen").Code);
            Assert.False(player.InitializedPlugin);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void InactiveRolesDisabledSourcesAndPolicyDoNotReadCode()
    {
        using var files = new TempProject();
        string file = Write(files, Module() with { Roles = [Worker] });
        using var editor = new PluginHost(files.ProjectPath, true, new object());
        Assert.Empty(editor.InspectV2().Entries);
        var source = Path.Combine(files.ProjectPath, "game", "demo.lua");
        using var disabled = new PluginHost(files.ProjectPath, false, new object(), disabledApplicationPlugins: [source]);
        Assert.Empty(disabled.InspectV2().Entries);
        File.WriteAllText(file, "{");
        using var blocked = new PluginHost(files.ProjectPath, false, new object(),
            loadedPolicy: new() { AllowPlugins = false });
        Assert.Empty(blocked.InspectV2([file]).Entries);
        using var hidden = new PluginHost(files.ProjectPath, false, new object(), disabledApplicationPlugins: [file]);
        Assert.Empty(hidden.InspectV2([file]).Entries);
    }

    [Theory]
    [InlineData("sandbox")]
    [InlineData("unrecognized")]
    [InlineData("noNetwork")]
    [InlineData("localFiles")]
    [InlineData("notGranted")]
    [InlineData("range")]
    public void DenyCSharpBeforeSourceRead(string reason)
    {
        using var files = new TempProject();
        Write(files, Module("code", "missing.cs") with
        {
            Permissions = [ExecuteCode], MinimumKneVersion = reason == "range" ? "9999.0" : null
        });
        var mode = reason switch { "sandbox" => PluginSandbox.Limited, "unrecognized" => "unknown", _ => PluginSandbox.Trusted };
        using var host = new PluginHost(files.ProjectPath, true, new object(), mode,
            loadedPolicy: new() { AllowNetwork = reason != "noNetwork", FileSystem = reason == "localFiles" ? "project" : "full" });
        Assert.Throws<InvalidOperationException>(() => host.InspectV2(grants: reason == "notGranted" ? null : All));
        Assert.False(host.InitializedPlugin);
    }

    [Theory]
    [InlineData(Network, "strict")]
    [InlineData(FileSystem, "strict")]
    [InlineData(Network, "limited")]
    [InlineData(FileSystem, "limited")]
    public void ExplicitGrantCannotExpandSandboxOrProjectPolicy(ExtensionPermission permission, string mode)
    {
        using var files = new TempProject();
        Write(files, Module() with { Permissions = [permission], LoadOnDemand = true });
        using var host = new PluginHost(files.ProjectPath, false, new object(), mode,
            loadedPolicy: new() { AllowNetwork = mode == "strict", FileSystem = mode == "strict" ? "full" : "project" });
        Assert.Throws<InvalidOperationException>(() => host.InspectV2(grants: All));
    }

    [Fact]
    public void DeferredSourceRequiresCurrentPermissionAndOriginalManifest()
    {
        using var files = new TempProject();
        var module = Module() with { LoadOnDemand = true, Permissions = [Network] };
        Write(files, module);
        var policy = new ProjectSecuritySettings();
        using var worker = new PluginHost(files.ProjectPath, false, new object(), PluginSandbox.Limited, loadedPolicy: policy);
        bool granted = true;
        var plan = worker.InspectV2(grants: (_, _, _) => granted ? [Network] : []);
        Assert.True(Assert.Single(plan.Entries).Deferred);
        Assert.Throws<KeyNotFoundException>(() => plan.PrepareDeferred("other"));
        granted = false;
        Assert.Throws<InvalidOperationException>(() => plan.PrepareDeferred("demo"));
        granted = true;
        policy.AllowNetwork = false;
        Assert.Throws<InvalidOperationException>(() => plan.PrepareDeferred("demo"));
        policy.AllowNetwork = true;
        files.Write(module.Source, "return 2");
        Assert.Equal("return 2", plan.PrepareDeferred("demo").Code);
        Write(files, module with { Permissions = [] });
        Assert.Throws<InvalidDataException>(() => plan.PrepareDeferred("demo"));
        worker.Dispose();
        Assert.Throws<ObjectDisposedException>(() => plan.PrepareDeferred("demo"));
    }

    [Theory]
    [InlineData("id")]
    [InlineData("source")]
    [InlineData("registration")]
    public void ConflictsAreRejectedBeforeAnySourceIsRead(string collision)
    {
        using var files = new TempProject();
        var first = Module() with
        {
            Permissions = [Blocks], Contributions = [new("same", ExtensionKind.Block)], LoadOnDemand = true
        };
        Write(files, first, "plugins/a.kneplugin.json");
        Write(files, first with
        {
            Id = collision == "id" ? first.Id : "different",
            Source = collision == "source" ? first.Source.ToUpperInvariant() : "other.lua",
            Contributions = collision == "registration" ? first.Contributions : []
        });
        using var worker = new PluginHost(files.ProjectPath, false, new object());
        Assert.Throws<InvalidDataException>(() => worker.InspectV2(grants: All));
    }

    [Fact]
    public void DeferredTwinChangeAndProcessSwitchAreRechecked()
    {
        using var files = new TempProject();
        Write(files, Module() with { LoadOnDemand = true });
        files.Write("game/demo.vlua", "visual");
        using var worker = new PluginHost(files.ProjectPath, false, new object());
        var plan = worker.InspectV2();
        Assert.EndsWith("demo.vlua", Assert.Single(plan.Entries).Source);
        var saved = Environment.GetEnvironmentVariable(EngineLaunch.PluginsEnvironment);
        try
        {
            Environment.SetEnvironmentVariable(EngineLaunch.PluginsEnvironment, "1");
            Assert.Empty(worker.InspectV2().Entries);
            Assert.Throws<InvalidOperationException>(() => plan.PrepareDeferred("demo"));
        }
        finally { Environment.SetEnvironmentVariable(EngineLaunch.PluginsEnvironment, saved); }
        files.Write("game/demo.lua", "replacement");
        Assert.Throws<InvalidDataException>(() => plan.PrepareDeferred("demo"));
    }

    [Fact]
    public void DuplicateGlobalAndProjectSourceIsRejectedBeforeGrants()
    {
        using var files = new TempProject();
        var global = Write(files, Module("global", "source.cs") with { Permissions = [ExecuteCode] },
            "shared/plugin.kneplugin.json");
        Write(files, Module("project", "shared/source.cs") with { Permissions = [ExecuteCode] });
        using var host = new PluginHost(files.ProjectPath, true, new object(), PluginSandbox.Trusted);
        Assert.Throws<InvalidDataException>(() => host.InspectV2([global],
            (_, _, _) => throw new InvalidOperationException("unexpected grant lookup")));
        Assert.Throws<OperationCanceledException>(() => host.InspectV2([global], token: new(true)));
        Assert.Throws<InvalidDataException>(() => host.InspectV2(Enumerable.Range(1, 65)
            .Select(i => Write(files, Module($"p{i}", $"{i}.lua"), $"shared/{i}.kneplugin.json")),
            includeProject: false));
    }

    [Fact]
    public void MissingPermissionListNeverInheritsLegacySandboxDefaults()
    {
        using var files = new TempProject();
        files.Write("plugins/bare.kneplugin.json",
            """{"apiVersion":2,"id":"bare","source":"game/bare.lua","roles":["Worker"],"contributions":[]}""");
        files.Write("game/bare.lua", "return 1");
        using var worker = new PluginHost(files.ProjectPath, false, new object(), PluginSandbox.Limited);
        var item = Assert.Single(worker.InspectV2(grants: All).Entries);
        Assert.Empty(item.Manifest.Permissions);
        Assert.Equal("return 1", item.Code);
    }

    [Fact]
    public void RejectsGlobalSourceSelectionAndRelativeEscapes()
    {
        using var files = new TempProject();
        using var host = new PluginHost(files.ProjectPath, true, new object());
        string source = files.Write("outside.lua", "return 3");
        Assert.Throws<InvalidDataException>(() => host.InspectV2([source]));
        string manifest = Write(files, Module("escape", "../outside.lua"));
        Assert.Throws<ArgumentException>(() => host.InspectV2([manifest], includeProject: false));
        Write(files, Module("abs", source));
        Assert.Throws<ArgumentException>(() => host.InspectV2());
        Write(files, Module() with { LicenseFile = "../outside.lua" });
        Assert.Throws<ArgumentException>(() => host.InspectV2());
        Write(files, Module("stream", "game/name:stream.lua"));
        Assert.Throws<ArgumentException>(() => host.InspectV2());
        Write(files, Module("defer", "outside.lua") with { LoadOnDemand = true });
        Assert.Throws<InvalidDataException>(() => host.InspectV2([manifest], includeProject: false));
    }

    [Fact]
    public void RejectsOversizeAndLegacyInputs()
    {
        using var files = new TempProject();
        var manifest = Module();
        string file = Write(files, manifest);
        using var host = new PluginHost(files.ProjectPath, true, new object());
        var source = files.Write(manifest.Source, "");
        using (var stream = File.OpenWrite(source)) stream.SetLength(8 * 1024 * 1024 + 1);
        Assert.Throws<InvalidDataException>(() => host.InspectV2());
        Write(files, manifest with { ReadmeFile = "readme.txt" });
        files.Write("plugins/readme.txt", new string('x', 256 * 1024 + 1));
        Assert.Contains("readme.txt", Assert.Throws<InvalidDataException>(() => host.InspectV2()).Message);
        File.WriteAllText(file, new string(' ', 65537));
        Assert.Throws<InvalidDataException>(() => host.InspectV2());
        File.WriteAllText(file, """{"apiVersion":1,"id":"demo","source":"game/demo.lua"}""");
        Assert.Throws<InvalidDataException>(() => host.InspectV2());
        for (int i = 0; i < 64; i++) files.Write($"plugins/{i}.kneplugin.json", "");
        Assert.Contains("64", Assert.Throws<InvalidDataException>(() => host.InspectV2()).Message);
    }
}
