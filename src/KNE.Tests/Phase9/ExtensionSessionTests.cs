// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using KNE.Plugins.Sdk;
using Xunit;
using static KNE.Plugins.Sdk.ExtensionPermission;

namespace KNE.Tests.Phase9;

public sealed class ExtensionSessionTests
{
    private static readonly JsonElement Empty = JsonSerializer.SerializeToElement(new { });

    private static ImmutableHashSet<ExtensionPermission> Grant(string file, string path, string id) =>
        [ExecuteCode, Blocks, UserInterface, FileSystem, Network];

    private static void Write(TempProject project, ExtensionManifest data, string code)
    {
        project.Write($"plugins/{data.Id}.kneplugin.json", Encoding.UTF8.GetString(data.ToUtf8()));
        project.Write(data.Source, code);
    }

    private static ExtensionManifest Module(string id, string extension = "cs") =>
        new(2, id, $"game/{id}.{extension}", [new(id, ExtensionKind.Block)])
        {
            Roles = [ExtensionRole.Editor, ExtensionRole.Worker],
            Permissions = extension == "cs" ? [ExecuteCode, Blocks] : [Blocks]
        };

    private static PluginHost Worker(TempProject project) =>
        new(project.ProjectPath, false, new object(), PluginSandbox.Trusted);

    private const string Code = """
        using System;
        using System.Text.Json;
        using System.Threading;
        using System.Threading.Tasks;
        using KNE.Plugins.Sdk;
        public sealed class Sample : IExtensionStartup
        {
            private int count;
            private IExtensionContext? old;
            public void Initialize(IExtensionContext context, CancellationToken token)
            {
                context.Subscribe(context.ExtensionId, "ready");
                old = context;
            }
            public async ValueTask<JsonElement> InvokeAsync(ExtensionEvent e, CancellationToken token)
            {
                if (e.Action == "expired") return JsonSerializer.SerializeToElement(old!.Role);
                if (e.Action == "wait") await Task.Delay(-1, token);
                if (e.Action == "late")
                {
                    try { await Task.Delay(-1, token); }
                    catch (OperationCanceledException) { }
                }
                if (e.Action == "read") return JsonSerializer.SerializeToElement(e.Context!.ReadText("asset.txt"));
                return JsonSerializer.SerializeToElement(++count);
            }
            public void Dispose() { }
        }
        """;

    [Fact]
    public async Task CompiledInstanceIsScopedAndStaleCallbacksCannotPublish()
    {
        using var project = new TempProject();
        Write(project, Module("demo"), Code);
        await using var host = Worker(project);
        var session = await host.OpenV2Async(grants: Grant);
        await Assert.ThrowsAsync<InvalidOperationException>(() => host.OpenV2Async(grants: Grant));
        Assert.Equal(1, Assert.Single(await session.PublishAsync("ready", Empty)).GetInt32());
        Assert.Equal(2, (await session.InvokeAsync(ExtensionKind.Block, "demo", "execute", Empty)).GetInt32());
        await Assert.ThrowsAsync<KeyNotFoundException>(() => session.InvokeAsync(ExtensionKind.GameScreen, "demo", "x", Empty));
        await Assert.ThrowsAsync<PluginSourceException>(() => session.InvokeAsync(ExtensionKind.Block, "demo", "expired", Empty));
        await Assert.ThrowsAsync<PluginSourceException>(() => session.InvokeAsync(ExtensionKind.Block, "demo", "read", Empty));

        using var cancellation = new CancellationTokenSource();
        var wait = session.InvokeAsync(ExtensionKind.Block, "demo", "wait", Empty, cancellation.Token);
        Assert.False(wait.IsCompleted);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
        Assert.Equal(3, Assert.Single(await session.PublishAsync("ready", Empty)).GetInt32());

        var late = session.InvokeAsync(ExtensionKind.Block, "demo", "late", Empty);
        var queued = session.PublishAsync("ready", Empty);
        Assert.False(queued.IsCompleted);
        await host.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => late);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.PublishAsync("ready", Empty));

        await using var replacement = Worker(project);
        var fresh = await replacement.OpenV2Async(grants: Grant);
        Assert.Equal(1, Assert.Single(await fresh.PublishAsync("ready", Empty)).GetInt32());
    }

    [Fact]
    public async Task FailedInitializationUnwindsInReverseOrderAndCanRetry()
    {
        using var project = new TempProject();
        string log = Path.Combine(project.Root, "cleanup.txt");
        string Source(string id) => Code.Replace("public void Dispose() { }",
            $"public void Dispose() => System.IO.File.AppendAllText(@\"{log}\", \"{id}\");");
        Write(project, Module("a"), Source("a"));
        Write(project, Module("b"), Source("b").Replace("old = context;", "throw new Exception(\"broken\");"));
        await using var host = Worker(project);
        var error = await Assert.ThrowsAsync<PluginSourceException>(() => host.OpenV2Async(grants: Grant));
        Assert.Contains("broken", error.Message);
        Assert.Null(error.InnerException);
        Assert.Equal("ba", File.ReadAllText(log));
        Write(project, Module("b"), Source("b"));
        var session = await host.OpenV2Async(grants: Grant);
        Assert.Equal([1, 1], (await session.PublishAsync("ready", Empty)).Select(r => r.GetInt32()));
        await session.DisposeAsync();
        await session.DisposeAsync();
        Assert.Equal("baba", File.ReadAllText(log));
    }

    private static GameCheckpoint Point(TempProject project, int score = 1) =>
        new(1, project.ProjectPath, "f", 1, [], new("dialogue", "", "Диалог", []),
            JsonSerializer.SerializeToElement(new { score }));

    private const string StatefulLua = """
        local initial = kne_get_state()
        function kne_invoke(id, action, payloadJson)
            if action == "initial" then return initial end
            if action == "write" then kne_set_state(payloadJson) end
            return kne_get_state()
        end
        """;

    [Theory]
    [InlineData("lua")]
    [InlineData("vlua")]
    public async Task HostRestoresByIdAfterDisabledAndUnloadedResaves(string language)
    {
        using var project = new TempProject();
        var script = Module("script", language) with { LoadOnDemand = true };
        Write(project, script, language == "lua" ? StatefulLua : VisualLua.ParseSource(StatefulLua).Serialize());
        Write(project, Module("managed"), """
            using System.Text.Json;
            using System.Threading;
            using System.Threading.Tasks;
            using KNE.Plugins.Sdk;
            public sealed class Counter : IExtensionStartup
            {
                public void Initialize(IExtensionContext context, CancellationToken token)
                {
                    if (context.State.ValueKind == JsonValueKind.Null)
                        context.State = JsonSerializer.SerializeToElement(10);
                }

                public ValueTask<JsonElement> InvokeAsync(ExtensionEvent e, CancellationToken token)
                {
                    if (e.Action == "write") e.Context!.State = e.Payload;
                    return ValueTask.FromResult(e.Context!.State);
                }

                public void Dispose() { }
            }
            """);
        var store = new GameSaveStore(project.ProjectPath, Path.Combine(project.Root, "saves"));
        await using (var first = Worker(project))
        {
            var session = await first.OpenV2Async(grants: Grant);
            Assert.Equal(10, (await session.InvokeAsync(ExtensionKind.Block, "managed", "read", Empty)).GetInt32());
            Assert.Equal(JsonValueKind.Null, (await session.InvokeAsync(ExtensionKind.Block, "script", "initial", Empty)).ValueKind);
            await session.InvokeAsync(ExtensionKind.Block, "script", "write", JsonSerializer.SerializeToElement(new { name = "Алиса" }));
            await session.InvokeAsync(ExtensionKind.Block, "managed", "write", JsonSerializer.SerializeToElement(17));
            await store.SaveAsync("quick", await session.CaptureCheckpointAsync(Point(project)));
        }

        // Recreate game state just like a fresh frame. No manual copying of the
        // old extension section and no execution of the disabled source.
        var disabled = Path.Combine(project.ProjectPath, script.Source);
        await using (var second = new PluginHost(project.ProjectPath, false, new object(), PluginSandbox.Trusted,
            disabledApplicationPlugins: [disabled]))
        {
            var session = await second.OpenV2Async(grants: Grant, checkpoint: await store.LoadAsync("quick"));
            await Assert.ThrowsAsync<KeyNotFoundException>(() => session.IncludeAsync("script"));
            Assert.Equal(17, (await session.InvokeAsync(ExtensionKind.Block, "managed", "read", Empty)).GetInt32());
            await session.InvokeAsync(ExtensionKind.Block, "managed", "write", JsonSerializer.SerializeToElement(29));
            await store.SaveAsync("quick", await session.CaptureCheckpointAsync(Point(project, 2)));
        }

        await using var third = Worker(project);
        var saved = await store.LoadAsync("quick");
        var next = await third.OpenV2Async(grants: Grant, checkpoint: saved);
        Assert.Equal(2, saved.State.GetProperty("score").GetInt32());
        Assert.Equal(29, (await next.InvokeAsync(ExtensionKind.Block, "managed", "read", Empty)).GetInt32());
        var beforeInclude = await next.CaptureCheckpointAsync(Point(project, 3));
        Assert.Equal("Алиса", beforeInclude.State.GetProperty(ExtensionSnapshot.Key)
            .GetProperty("script").GetProperty("name").GetString());
        var initial = await next.InvokeAsync(ExtensionKind.Block, "script", "initial", Empty);
        Assert.Equal("Алиса", initial.GetProperty("name").GetString());
    }

    [Fact]
    public async Task DisabledHostPreservesUnknownIdsIncludingNullAndFalse()
    {
        using var project = new TempProject();
        project.Write("plugins/bad.kneplugin.json", "not read");
        var original = Point(project) with { State = JsonElement.Parse("""
            {"score":1,"__kne_extensions_v2":{"gone":null,"Gone":false,"unknown":[3,4]}}
            """) };
        await using var host = new PluginHost(project.ProjectPath, false, new object(),
            loadedPolicy: new() { AllowPlugins = false });
        var session = await host.OpenV2Async(checkpoint: original);
        var checkpoint = await session.CaptureCheckpointAsync(Point(project, 2));
        var snapshots = checkpoint.State.GetProperty(ExtensionSnapshot.Key);
        Assert.Equal(JsonValueKind.Null, snapshots.GetProperty("gone").ValueKind);
        Assert.False(snapshots.GetProperty("Gone").GetBoolean());
        Assert.Equal(4, snapshots.GetProperty("unknown")[1].GetInt32());
        Assert.Equal(2, checkpoint.State.GetProperty("score").GetInt32());
    }

    [Fact]
    public async Task CapturingExistingCheckpointKeepsUnclaimedIdsAndOverridesOnlyCurrentModule()
    {
        using var project = new TempProject();
        Write(project, Module("script", "lua"), StatefulLua);
        await using var host = Worker(project);
        var session = await host.OpenV2Async(grants: Grant);
        var point = Point(project) with { State = JsonElement.Parse("""
            {"score":3,"__kne_extensions_v2":{"other":false,"script":1}}
            """) };
        await session.InvokeAsync(ExtensionKind.Block, "script", "write", JsonElement.Parse("null"));
        var current = (await session.CaptureCheckpointAsync(point)).State.GetProperty(ExtensionSnapshot.Key);
        Assert.False(current.GetProperty("other").GetBoolean());
        Assert.Equal(JsonValueKind.Null, current.GetProperty("script").ValueKind);
        Assert.Equal(1, point.State.GetProperty(ExtensionSnapshot.Key).GetProperty("script").GetInt32());
    }

    [Theory]
    [InlineData("{\"__kne_extensions_v2\":{\"x\":1,\"x\":2}}")]
    [InlineData("{\"__kne_extensions_v2\":{},\"__kne_extensions_v2\":{}}")]
    [InlineData("{\"__kne_extensions_v2\":null}")]
    public async Task AmbiguousStateCannotSilentlyOverwriteDisabledData(string json)
    {
        using var project = new TempProject();
        await using var host = Worker(project);
        var invalid = Point(project) with { State = JsonElement.Parse(json) };
        await Assert.ThrowsAsync<InvalidDataException>(() => host.OpenV2Async(checkpoint: invalid));
        var session = await host.OpenV2Async();
        await Assert.ThrowsAsync<InvalidDataException>(() => session.CaptureCheckpointAsync(invalid));
    }

    [Fact]
    public async Task RejectedWritesDoNotReplaceLastCommittedSnapshot()
    {
        using var project = new TempProject();
        Write(project, Module("script", "lua"), """
            kne_set_state("7")
            function kne_invoke(id, action, payload)
                if action == "read" then return kne_get_state() end
                kne_set_state("42")
                if action == "badState" then kne_set_state("not JSON") end
                if action == "tooBig" then kne_set_state(string.rep("x", 262145)) end
                if action == "badReply" then return "not JSON" end
                if action == "fail" then error("test") end
                return "3"
            end
            """);
        await using var host = Worker(project);
        var session = await host.OpenV2Async(grants: Grant);
        foreach (var action in new[] { "badState", "tooBig", "badReply", "fail" })
            await Assert.ThrowsAsync<PluginSourceException>(() =>
                session.InvokeAsync(ExtensionKind.Block, "script", action, Empty));
        await Assert.ThrowsAsync<InvalidDataException>(() => session.ExecuteBlockAsync("script", Empty, 2));
        Assert.Equal(7, (await session.InvokeAsync(ExtensionKind.Block, "script", "read", Empty)).GetInt32());
        Assert.Equal(3, await session.ExecuteBlockAsync("script", Empty, 3));
        Assert.Equal(42, (await session.InvokeAsync(ExtensionKind.Block, "script", "read", Empty)).GetInt32());
    }

    [Fact]
    public async Task SaveQueuedBehindCancelledCallbackDoesNotSeeItsWrite()
    {
        using var project = new TempProject();
        Write(project, Module("managed"), Code.Replace("old = context;", """
            old = context;
            using var doc = JsonDocument.Parse("10");
            context.State = doc.RootElement;
            """).Replace("if (e.Action == \"expired\") return JsonSerializer.SerializeToElement(old!.Role);", """
            if (e.Action == "expired") old!.State = e.Payload;
            e.Context!.State = e.Payload;
            """));
        await using var host = Worker(project);
        var session = await host.OpenV2Async(grants: Grant);
        await Assert.ThrowsAsync<PluginSourceException>(() =>
            session.InvokeAsync(ExtensionKind.Block, "managed", "expired", Empty));
        using var cancellation = new CancellationTokenSource();
        var pending = session.InvokeAsync(ExtensionKind.Block, "managed", "late", Empty, cancellation.Token);
        var save = session.CaptureCheckpointAsync(Point(project));
        Assert.False(save.IsCompleted);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(10, (await save).State.GetProperty(ExtensionSnapshot.Key).GetProperty("managed").GetInt32());
    }

    [Fact]
    public async Task IndentationInSlotDoesNotIncreaseSnapshotBudget()
    {
        using var project = new TempProject();
        var store = new GameSaveStore(project.ProjectPath, Path.Combine(project.Root, "saves"));
        var payload = JsonSerializer.SerializeToElement(new int[32000]);
        var checkpoint = Point(project) with { State = ExtensionSnapshot.Merge(Empty,
            new Dictionary<string, JsonElement> { ["gone"] = payload }) };
        await store.SaveAsync("quick", checkpoint);
        var restored = await store.LoadAsync("quick");
        Assert.True(restored.State.GetProperty(ExtensionSnapshot.Key).GetProperty("gone").GetRawText().Length >
            ExtensionSnapshot.MaximumBytes);
        Assert.Equal(32000, ExtensionSnapshot.Read(restored.State)["gone"].GetArrayLength());
    }

    [Fact]
    public async Task GameSlotRoundTripsExtensionSnapshotsWithoutChangingGameVariables()
    {
        using var project = new TempProject();
        var store = new GameSaveStore(project.ProjectPath, Path.Combine(project.Root, "saves"));
        var game = JsonSerializer.SerializeToElement(new { score = 2 });
        var snapshots = ExtensionSnapshot.Read(game);
        Assert.Empty(snapshots);
        using (var doc = JsonDocument.Parse("{\"player\":\"Алиса\"}"))
            snapshots.Add("sample", ExtensionSnapshot.Copy(doc.RootElement));
        snapshots.Add("other", JsonSerializer.SerializeToElement(false));
        var point = new GameCheckpoint(1, project.ProjectPath, "f", 1, [], new("dialogue", "", "Диалог", []),
            ExtensionSnapshot.Merge(game, snapshots));
        await store.SaveAsync("quick", point);
        var loaded = (await store.LoadAsync("quick")).State;
        var restored = ExtensionSnapshot.Read(loaded);
        Assert.Equal(2, loaded.GetProperty("score").GetInt32());
        Assert.Equal("Алиса", restored["sample"].GetProperty("player").GetString());
        Assert.False(restored["other"].GetBoolean());
        Assert.False(game.TryGetProperty(ExtensionSnapshot.Key, out _));
        Assert.Throws<InvalidDataException>(() => ExtensionSnapshot.Copy(
            JsonSerializer.SerializeToElement(new string('x', ExtensionSnapshot.MaximumBytes))));
    }

    [Fact]
    public async Task EditorMayDescribeButOnlyWorkerExecutesBlockAndValidatesPort()
    {
        using var project = new TempProject();
        Write(project, Module("demo"), Code);
        await using var editor = new PluginHost(project.ProjectPath, true, new object(), PluginSandbox.Trusted);
        var view = await editor.OpenV2Async(grants: Grant);
        await Assert.ThrowsAsync<InvalidOperationException>(() => view.ExecuteBlockAsync("demo", Empty, 1));
        await using var worker = Worker(project);
        var session = await worker.OpenV2Async(grants: Grant);
        Assert.Equal(1, await session.ExecuteBlockAsync("demo", Empty, 1));
        await Assert.ThrowsAsync<InvalidDataException>(() => session.ExecuteBlockAsync("demo", Empty, 1));
    }

    [Fact]
    public async Task PrivateLuaStatesRouteEventsAndCompileDeferredVisualLuaOnlyOnce()
    {
        using var project = new TempProject();
        const string source = """
            assert(io == nil and debug == nil and luanet == nil and require == nil and os == nil)
            assert(kne_role == 'Worker' and counter == nil)
            counter = 0
            kne_on(kne_id, 'ready')
            function kne_invoke(id, action, payload)
                assert(kne_id == id)
                if action == 'echo' then return payload end
                if action == 'invalid' then return 'not-json' end
                if action == 'execute' then return '2' end
                counter = counter + 1
                return tostring(counter)
            end
            """;
        Write(project, Module("eager", "lua"), source);
        Write(project, Module("late", "vlua") with { LoadOnDemand = true }, "invalid graph");
        await using var host = Worker(project);
        var session = await host.OpenV2Async(grants: Grant);
        Assert.Equal(1, Assert.Single(await session.PublishAsync("ready", Empty)).GetInt32());
        project.Write("game/late.vlua", VisualLua.ParseSource(source).Serialize());
        Assert.Equal(2, await session.ExecuteBlockAsync("late", Empty, 3));
        project.Write("game/late.vlua", "invalid graph");
        await session.IncludeAsync("late");
        Assert.Equal([2, 1], (await session.PublishAsync("ready", Empty)).Select(r => r.GetInt32()));
        var data = JsonSerializer.SerializeToElement("ёж");
        Assert.Equal("ёж", (await session.InvokeAsync(ExtensionKind.Block, "late", "echo", data)).GetString());
        await Assert.ThrowsAsync<PluginSourceException>(() =>
            session.InvokeAsync(ExtensionKind.Block, "late", "invalid", Empty));
    }

    [Fact]
    public async Task SingleLuaEntryReceivesRegistrationAndActionRegardlessOfOtherFunctionNames()
    {
        using var project = new TempProject();
        var module = Module("script", "lua") with
        {
            Contributions = [new("left", ExtensionKind.Block), new("right", ExtensionKind.Block)]
        };
        Write(project, module, """
            kne_on("right", "ready")
            function ready() error("wrong callback") end
            function kne_invoke(id, action, payloadJson)
                assert(kne_id == "script")
                if id == "left" then return payloadJson end
                assert(id == "right" and action == "ready")
                return '42'
            end
            """);
        Write(project, Module("startup", "lua") with { Contributions = [] }, "assert(kne_id == 'startup')");
        await using var host = Worker(project);
        var session = await host.OpenV2Async(grants: Grant);
        Assert.Equal(42, Assert.Single(await session.PublishAsync("ready", Empty)).GetInt32());
        Assert.Equal(2, await session.ExecuteBlockAsync("left", JsonSerializer.SerializeToElement(2), 3));
    }

    [Fact]
    public async Task MissingDeferredEntryDoesNotLeaveSubscriptionAndCanRetry()
    {
        using var project = new TempProject();
        var module = Module("late", "lua") with { LoadOnDemand = true };
        Write(project, module, "kne_on('late', 'ready')\nkne_set_state('17')");
        await using var host = Worker(project);
        var session = await host.OpenV2Async(grants: Grant);
        var error = await Assert.ThrowsAsync<PluginSourceException>(() => session.IncludeAsync("late"));
        Assert.Contains("kne_invoke", error.Message);
        Assert.Empty(await session.PublishAsync("ready", Empty));
        var afterFailure = await session.CaptureCheckpointAsync(Point(project));
        Assert.False(afterFailure.State.TryGetProperty(ExtensionSnapshot.Key, out _));
        project.Write(module.Source, """
            assert(kne_get_state() == 'null')
            kne_on('late', 'ready')
            function kne_invoke() return '42' end
            """);
        await session.IncludeAsync("late");
        Assert.Equal(42, Assert.Single(await session.PublishAsync("ready", Empty)).GetInt32());
    }

    [Fact]
    public async Task VisualLuaInitPriorityPrecedesCatalogOrder()
    {
        using var project = new TempProject();
        Write(project, Module("a", "lua"), "init(10)\nerror('wrong order')");
        Write(project, Module("z", "vlua"), VisualLua.ParseSource("init(-5)\nerror('first module')").Serialize());
        await using var host = Worker(project);
        var error = await Assert.ThrowsAsync<PluginSourceException>(() => host.OpenV2Async(grants: Grant));
        Assert.EndsWith("z.vlua", error.File);
        Assert.Contains("first module", error.Message);
    }

    [Theory]
    [InlineData("while true do end", "Лимит")]
    [InlineData("kne_read_text('asset.txt')", "FileSystem")]
    [InlineData("kne_http_get('invalid')", "Network")]
    [InlineData("kne_on('foreign', 'event')", "Регистрация")]
    public async Task RestrictedModuleFailsBeforeRegistration(string source, string reason)
    {
        using var project = new TempProject();
        Write(project, Module("demo", "lua"), source);
        await using var host = new PluginHost(project.ProjectPath, false, new object(), PluginSandbox.Strict);
        var error = await Assert.ThrowsAsync<PluginSourceException>(() => host.OpenV2Async(grants: Grant));
        Assert.Contains(reason, error.Message);
    }

    [Fact]
    public async Task RetiredHostAndDiagnosticDoNotKeepPluginAssemblyAlive()
    {
        using var project = new TempProject();
        Write(project, Module("demo"), Code.Replace("class Sample", "class RetiredV2Sample"));
        await using var host = Worker(project);
        var session = await host.OpenV2Async(grants: Grant);
        var error = await Assert.ThrowsAsync<PluginSourceException>(() =>
            session.InvokeAsync(ExtensionKind.Block, "demo", "expired", Empty));
        var context = ObserveContext();
        await host.DisposeAsync();
        for (int i = 0; i < 10 && context.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.False(context.IsAlive);
        GC.KeepAlive(error);
        GC.KeepAlive(session);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ObserveContext() => new(AssemblyLoadContext.All.Single(c =>
        c.IsCollectible && c.Assemblies.Any(a => a.GetType("RetiredV2Sample") != null)));

    [Fact]
    public async Task CannotCompileAgainstLegacyHostAndRevocationBlocksRunningInstance()
    {
        using var project = new TempProject();
        var module = Module("demo") with { Permissions = [ExecuteCode, Blocks, FileSystem] };
        Write(project, module, Code + "\npublic class Leak { public KNE.PluginApi? api; }");
        await using var host = Worker(project);
        var error = await Assert.ThrowsAsync<PluginSourceException>(() => host.OpenV2Async(grants: Grant));
        Assert.Contains("PluginApi", error.Message);
        Assert.NotNull(error.Line);
        Write(project, module, Code);
        project.Write("asset.txt", "текст");
        bool enabled = true;
        var session = await host.OpenV2Async(grants: (file, path, id) => enabled ? Grant(file, path, id) : []);
        Assert.Equal("текст", (await session.InvokeAsync(ExtensionKind.Block, "demo", "read", Empty)).GetString());
        enabled = false;
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.PublishAsync("ready", Empty));
    }
}
