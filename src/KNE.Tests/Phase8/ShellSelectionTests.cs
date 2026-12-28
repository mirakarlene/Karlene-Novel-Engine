// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using KNE.Tests.Compatibility;
using KNE.Tests.Phase4;
using Xunit;

namespace KNE.Tests.Phase8;

public sealed class ShellSelectionTests
{
    private static readonly PlayerCompatibility Approved = new(new("A", GameFeature.Dialogue | GameFeature.Menu), []);
    private static PlayerShellRequest Request(string api = "auto") =>
        PlayerShellRequest.Resolve(new("lidara", api), default, default);

    [Fact]
    public void IndependentPrecedenceForEveryPairOfSources()
    {
        foreach (var shell in Enum.GetValues<ChoiceOrigin>())
        foreach (var api in Enum.GetValues<ChoiceOrigin>())
        {
            ShellOptions At(ChoiceOrigin level) => new(shell < level ? null : shell == level ? "lidara" : "wpf",
                api < level ? null : api == level ? "opengl" : "vulkan");
            var result = PlayerShellRequest.Resolve(At(ChoiceOrigin.CommandLine), At(ChoiceOrigin.Environment), At(ChoiceOrigin.Settings));
            Assert.Equal(shell, result.ShellSource);
            Assert.Equal(api, result.ApiSource);
            Assert.Equal(shell == ChoiceOrigin.Default ? PlayerShell.Wpf : PlayerShell.Lidara, result.Shell);
            Assert.Equal(api == ChoiceOrigin.Default ? PlayerApi.Auto : PlayerApi.OpenGL, result.Api);
        }
        Assert.Equal(PlayerShell.Wpf, PlayerShellRequest.Resolve(new("wpf", null), new("lidara", null), default).Shell);
    }

    [Fact]
    public void OptionsPreservePositionalArgumentsAndDoNotReachServices()
    {
        string[] args = ["--play-project", "--player-shell=wpf", "area", "--player-api=opengl", "--player-shell=lidara"];
        Assert.Equal(new LaunchSelection.Playtest(args[1], args[2]), LaunchSelection.ForWindow(args, LaunchSelection.Build.Editor));
        Assert.Equal(new ShellOptions("lidara", "opengl"), ShellOptions.Parse(args[3..]));
        Assert.IsType<LaunchSelection.Playtest>(LaunchSelection.ForWindow(
            ["--play-project", @"C:\проект с пробелами", "area", "--player-api=auto"], LaunchSelection.Build.Editor));
        Assert.Throws<ArgumentException>(() => ShellOptions.Parse(["--player-shell"]));
        Assert.Throws<ArgumentException>(() => PlayerShellRequest.Resolve(ShellOptions.Parse(["--player-api="]), default, default));
        Assert.IsType<LaunchSelection.Editor>(LaunchSelection.ForWindow([.. args, "--extra"], LaunchSelection.Build.Editor));
        Assert.Throws<ArgumentException>(() => ShellOptions.Parse(["--player-api=auto", "--player-api=auto"]));
        Assert.Throws<ArgumentException>(() => ShellOptions.Parse(["--player-mode=test"]));
        Assert.Throws<ArgumentException>(() => PlayerShellRequest.Resolve(default, new("other", null), default));
        Assert.Throws<ArgumentException>(() => Request("directx"));
        var helper = EngineLaunch.CreateStartInfo();
        helper.Environment[ShellOptions.ApiVariable] = "vulkan";
        helper.Environment[ShellOptions.ShellVariable] = "lidara";
        helper.Environment["KNE_PLAYER_PRESENTATION"] = "untouched";
        ShellOptions.ExcludeFromHelper(helper);
        Assert.False(helper.Environment.ContainsKey(ShellOptions.ApiVariable));
        Assert.False(helper.Environment.ContainsKey(ShellOptions.ShellVariable));
        Assert.Equal("untouched", helper.Environment["KNE_PLAYER_PRESENTATION"]);
    }

    [Fact]
    public void OnlyVerifiedAbsenceOfRequirementsIsAdmitted()
    {
        var item = new PluginDescriptor("id", 1, PluginRole.Player, ImmutableDictionary<string,int>.Empty,
            PluginRequirements.Unknown, true);
        ShellPlan Plan(params PluginDescriptor[] items) => ShellPlan.Decide(Request(), Approved with { Plugins = [.. items] });
        Assert.True(Plan().TryLidara);
        Assert.Equal("unknown-inventory", ShellPlan.Decide(Request(), Approved with { Plugins = null }).Reason);
        Assert.Equal("unknown-v1", Plan(item).Reason);
        Assert.Equal("requires-wpf", Plan(item with { Role = PluginRole.Worker, Requirements = PluginRequirements.Wpf }).Reason);
        Assert.Equal("plugins-not-admitted", Plan(item with { Requirements = PluginRequirements.Portable }).Reason);
        Assert.Throws<InvalidDataException>(() => Plan(item, item with { Role = PluginRole.Editor }));
        Assert.Throws<InvalidDataException>(() => Plan(item with { SchemaVersion = 2 }));
        foreach (var capability in new[] { GameFeature.Video, GameFeature.Diagnostics, GameFeature.PluginUi,
            GameFeature.CustomLua, GameFeature.SystemPrompt, (GameFeature)65536 })
            Assert.Equal("unsupported-feature", ShellPlan.Decide(Request(), new(new("test", capability), [])).Reason);
    }

    [Theory]
    [InlineData("A")]
    [InlineData("AChoice")]
    [InlineData("A-min")]
    [InlineData("B")]
    [InlineData("C")]
    [InlineData("Cmotion")]
    [InlineData("D")]
    [InlineData("E")]
    public async Task ExactReviewedInputsAndNoStaleAdmission(string id)
    {
        using var copy = new CompatibilityProject(id[..1]);
        if (id == "Cmotion")
        {
            string path = Path.Combine(copy.Root, "game/negative.kneshader");
            File.WriteAllText(path, File.ReadAllText(path).Replace("ShaderInvert", "ShaderScanlines"));
        }
        if (id == "AChoice")
            File.WriteAllText(Path.Combine(copy.Root, "game/scenes/main.krl"), PlayerReferenceTests.ChoiceScript);
        if (id == "A-min") PrepareMinimal(copy);
        var project = await copy.LoadAsync();
        PlayerCompatibility Inspect() => PlayerCompatibility.Read(project, true, default);
        var scan = Inspect();
        Assert.Equal(id, scan.Game?.Version);
        Assert.Equal(id == "A-min", ShellPlan.Decide(Request(), scan).TryLidara);
        Assert.Equal(id != "A-min", scan.Game!.Features.HasFlag(GameFeature.Diagnostics));
        File.WriteAllText(Path.Combine(copy.Root, "log.txt"), "diagnostic");
        Assert.Equal(scan.Game, Inspect().Game);
        File.WriteAllText(Path.Combine(copy.Root, "new.lua"), "-- new");
        Assert.Null(Inspect().Game);
        File.Delete(Path.Combine(copy.Root, "new.lua"));
        File.AppendAllText(project.InitScriptPath, " ");
        Assert.Null(Inspect().Game);
    }

    // Keep the 8.0 files intact. The minimal control has no console shortcut,
    // timed choice or input field, and exercises both menu return paths.
    internal static void PrepareMinimal(CompatibilityProject copy)
    {
        // The native player and the established host must run identical
        // bytes, including the absence of a terminal newline in A-min.
        static string Read(string name)
        {
            using var input = typeof(ShellSelectionTests).Assembly.GetManifestResourceStream("A-min." + name)!;
            using var reader = new StreamReader(input);
            return reader.ReadToEnd().Replace("\r\n", "\n").TrimEnd('\n');
        }
        File.WriteAllText(Path.Combine(copy.Root, "engine/game.json"), Read("game.json"));
        File.WriteAllText(Path.Combine(copy.Root, "game/scenes/main.krl"), Read("main.krl"));
    }

    [Fact]
    public async Task SettingsAndOneLaunchOverridesUseTheSameProjectWithoutRewritingIt()
    {
        using var copy = new CompatibilityProject("A");
        PrepareMinimal(copy);
        using var user = new TempProject();
        var store = new UserSettingsStore(Path.Combine(user.ProjectPath, "settings.json"));
        await store.SaveAsync(new UserSettings { Editor = new() { PlayerShell = "lidara", PlayerApi = "auto" } });
        var launch = await PlayerRoles.LoadPlaytestAsync(new(copy.Root, "0,0,1280,720"), store, default);
        var options = new ShellOptions("lidara", "auto");
        Assert.Equal(options, launch.Preferences);
        foreach (var request in new[]
        {
            PlayerShellRequest.Resolve(options, default, default),
            PlayerShellRequest.Resolve(default, options, default),
            PlayerShellRequest.Resolve(default, default, launch.Preferences),
            PlayerShellRequest.Resolve(options, options, launch.Preferences)
        })
        {
            var harness = new Harness { Initial = PlayerCompatibility.Read(launch.Project, true, default) };
            await harness.Open(request);
            Assert.Equal(["Vulkan", "dispose", "OpenGL", "dispose", "Wpf"], harness.Calls);
            Assert.Contains("reason=surface-unavailable result=selected", harness.Log.Last());
        }
        Assert.Equal(PlayerShell.Wpf, PlayerShellRequest.Resolve(new("wpf", null), default, launch.Preferences).Shell);
        Assert.Equal("lidara", (await store.LoadAsync()).Editor.PlayerShell);
        Assert.Equal("A-min", ReviewedGame.Identify(launch.Project, default)?.Version);
    }

    [Fact]
    public async Task RealEditorProcessResolvesOverridesBeforeOpeningOneWpfOwner()
    {
        using var copy = new CompatibilityProject("A");
        PrepareMinimal(copy);
        var start = ProjectPlaytest.CreateStartInfo(copy.Root, new System.Windows.Rect(0, 0, 1280, 720));
        start.ArgumentList.Add("--player-shell=lidara");
        start.Environment[ShellOptions.ShellVariable] = "wpf";
        start.Environment[ShellOptions.ApiVariable] = "auto";
        start.Environment[EngineLaunch.PluginsEnvironment] = "1";
#if KNE_LIDARA_PLAYTEST
        // Force failure in the child only. A WPF fallback must not start
        // a second worker or retain an SDL window from the failed probes.
        start.Environment["SDL_VIDEO_DRIVER"] = "kne-unavailable";
        const string reason = "surface-unavailable";
#else
        const string reason = "missing-implementation";
#endif
        var attempts = await ObserveAsync(start);
        Assert.All(attempts, e => Assert.Contains("editor shell=Lidara/CommandLine api=Auto/Environment", e.Detail));
        Assert.Collection(attempts,
            e => Assert.Contains("result=A-min", e.Detail),
            e => Assert.Contains($"route=Lidara/Vulkan reason={reason}", e.Detail),
            e => Assert.Contains($"route=Lidara/OpenGL reason={reason}", e.Detail),
            e => Assert.Contains($"route=Wpf reason={reason} result=selected", e.Detail));
    }

    internal static async Task VerifyExportSourcesAsync(string executable)
    {
        foreach (bool cli in new[] { true, false })
        {
            var start = new ProcessStartInfo(executable) { WorkingDirectory = Path.GetDirectoryName(executable)! };
            ShellOptions.ExcludeFromHelper(start);
            start.Environment[EngineLaunch.PluginsEnvironment] = "0";
            if (cli)
            {
                start.ArgumentList.Add("--system-restart");
                start.ArgumentList.Add("--player-shell=lidara");
            }
            else start.Environment[ShellOptions.ShellVariable] = "lidara";
            var attempts = await ObserveAsync(start);
            string source = cli ? "CommandLine" : "Environment";
            Assert.All(attempts, e => Assert.Contains($"export shell=Lidara/{source} api=Auto/Default", e.Detail));
            Assert.Collection(attempts, e => Assert.Contains("route=compatibility", e.Detail),
                e => Assert.Contains("route=Wpf reason=unknown-v1 result=selected", e.Detail));
        }
    }

    private static async Task<EngineTraceEntry[]> ObserveAsync(ProcessStartInfo start)
    {
        // Keep the observer outside the project. Its own DLL and traces would
        // invalidate the inventory before the first frame.
        using var observer = new TempProject();
        string root = observer.ProjectPath;
        string hook = Path.Combine(root, "LaunchHook.dll");
        LaunchTests.CompileHook(hook, """
            using System;
            using System.IO;
            internal static class CheckEnvironment
            {
                [System.Runtime.CompilerServices.ModuleInitializer]
                internal static void Observe()
                {
                    if (Environment.GetEnvironmentVariable("KNE_PLAYER_API") != null ||
                        Environment.GetEnvironmentVariable("KNE_PLAYER_SHELL") != null)
                        File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("KNE_ROLE_TRACE"),
                            Environment.ProcessId + ".options"), "present");
                }
            }
            """);
        start.Environment["DOTNET_STARTUP_HOOKS"] = hook;
        start.Environment["KNE_ROLE_TRACE"] = root;
        start.Environment["KNE_ROLE_GAME"] = "1";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        using var child = Process.Start(start)!;
        try
        {
            await child.WaitForExitAsync(timeout.Token);
            Assert.Equal(0, child.ExitCode);
            string marker = Path.Combine(root, child.Id + ".trace");
            string[] helpers = await LaunchTests.WaitForHelpersAsync(root, marker, 3, timeout.Token);
            var inheritors = Directory.GetFiles(root, "*.options");
            if (start.Environment.ContainsKey(ShellOptions.ShellVariable))
                Assert.Equal(child.Id + ".options", Path.GetFileName(Assert.Single(inheritors)));
            else Assert.Empty(inheritors);
            var events = File.ReadAllLines(marker);
            Assert.Single(events, line => line == "App/GameWindow");
            Assert.DoesNotContain("startup failed", events);
            var args = helpers.Select(file => File.ReadAllLines(file + ".args")).ToArray();
            Assert.Single(args, argv => argv.Contains("--lua-worker"));
            string journal = Assert.Single(args, argv => argv.Contains("--engine-watchdog"))[^1];
            return EngineDiagnostics.Read(journal).Trace.Where(e => e.Operation == "Игровая оболочка").ToArray();
        }
        finally
        {
            if (!child.HasExited) { child.Kill(entireProcessTree: true); await child.WaitForExitAsync(); }
        }
    }

    [Theory]
    [InlineData(PluginRole.Player)]
    [InlineData(PluginRole.Worker)]
    public async Task UnverifiedPluginCannotOpenGraphicsOrOverrideInvalidSchema(PluginRole role)
    {
        var descriptor = new PluginDescriptor("v1", 1, role, ImmutableDictionary<string,int>.Empty,
            PluginRequirements.Unknown, true);
        var harness = new Harness { Initial = Approved with { Plugins = [descriptor] }, Available = "Vulkan" };
        await harness.Open(Request());
        Assert.Contains("reason=unknown-v1", harness.Log.Last());
        await Assert.ThrowsAsync<PlayerShellException>(() => harness.Open(Request("vulkan")));
        harness.Initial = Approved with { Plugins = [descriptor, descriptor with { SchemaVersion = 2 }] };
        await Assert.ThrowsAsync<InvalidDataException>(() => harness.Open(Request()));
        Assert.Equal(["Wpf"], harness.Calls);
    }

    [Fact]
    public async Task ProjectAndApplicationPoliciesAreAppliedBeforeParsingBothRoles()
    {
        using var project = new CompatibilityProject("E");
        using var external = new TempProject();
        string source = external.Write("ui.cs", """
            [KnePluginContribution("screens", 1)]
            public class Ui { public void Execute() => throw new Exception(); }
            """);
        var info = await project.LoadAsync();
        info.ApplicationPlugins = [source];
        PlayerCompatibility Read(bool enabled = true) => PlayerCompatibility.Read(info, enabled, default);
        var both = Read().Plugins!.Value;
        Assert.Equal(new[] { PluginRole.Player, PluginRole.Worker, PluginRole.Player, PluginRole.Worker }, both.Select(p => p.Role));
        Assert.All(both.Take(2), d => Assert.Equal(PluginRequirements.Wpf, d.Requirements));
        Assert.All(both.Skip(2), d => Assert.Equal("compat", d.Id));
        info.DisabledApplicationPlugins = [source];
        Assert.Equal(2, Read().Plugins!.Value.Length);
        info.DisabledApplicationPlugins = [Path.Combine(project.Root, "game/plugins/Ui.cs")];
        Assert.All(Read().Plugins!.Value, d => Assert.Equal(PluginRequirements.Wpf, d.Requirements));
        info.PluginSandboxMode = PluginSandbox.Strict;
        Assert.Null(Read().Plugins);
        Assert.Empty(Read(false).Plugins!.Value);
        info.PluginSandboxMode = PluginSandbox.Trusted;
        info.Engine.Security.AllowPlugins = false;
        Assert.Empty(Read().Plugins!.Value);
    }

    [Theory]
    [InlineData("auto", "Vulkan", "Vulkan,commit,dispose")]
    [InlineData("auto", "OpenGL", "Vulkan,dispose,OpenGL,commit,dispose")]
    [InlineData("auto", "none", "Vulkan,dispose,OpenGL,dispose,Wpf")]
    [InlineData("opengl", "OpenGL", "OpenGL,commit,dispose")]
    [InlineData("vulkan", "OpenGL", "Vulkan,dispose")]
    [InlineData("opengl", "Vulkan", "OpenGL,dispose")]
    public async Task OrderedAttempts(string api, string available, string expected)
    {
        var harness = new Harness { Available = available };
        var task = harness.Open(Request(api));
        if (available == "none" || expected.Contains("commit")) Assert.Same(harness, await task);
        else await Assert.ThrowsAsync<PlayerShellException>(() => task);
        Assert.Equal(expected, string.Join(',', harness.Calls));
        Assert.All(harness.Log, s => { Assert.Contains("ms=", s); Assert.Contains("shell=Lidara/CommandLine", s); });
        Assert.Equal(expected.Contains("commit") || expected.Contains("Wpf") ? 1 : 0, harness.Log.Count(s => s.Contains("result=selected")));
    }

    [Fact]
    public async Task NoDeviceForDefaultForcedWpfOrRejectedProject()
    {
        foreach (var request in new[] { default(PlayerShellRequest), PlayerShellRequest.Resolve(new("wpf", "vulkan"), default, default) })
        {
            var control = new Harness();
            await control.Open(request);
            Assert.Equal(0, control.Reads);
            Assert.Equal(["Wpf"], control.Calls);
        }
        var blocked = new Harness { Initial = new(null, null) };
        await blocked.Open(Request());
        await Assert.ThrowsAsync<PlayerShellException>(() => blocked.Open(Request("vulkan")));
        Assert.Equal(["Wpf"], blocked.Calls);
        var missing = new Harness();
        await Assert.ThrowsAsync<PlayerShellException>(() => missing.Open(Request(), false));
        Assert.Equal(["Vulkan", "dispose", "OpenGL", "dispose"], missing.Calls);
    }

    [Fact]
    public async Task ChangedInputsReleaseBeforeFallbackAndMismatchCannotSucceed()
    {
        var changed = new Harness { Available = "Vulkan", Second = new(null, null) };
        await changed.Open(Request());
        Assert.Equal(["Vulkan", "dispose", "Wpf"], changed.Calls);
        Assert.Contains("inputs-changed", changed.Log.Last());
        var wrong = new Harness { Available = "Vulkan", Mismatch = true };
        await Assert.ThrowsAsync<InvalidOperationException>(() => wrong.Open(Request()));
        Assert.Equal(["Vulkan", "dispose"], wrong.Calls);
    }

    [Fact]
    public async Task ProgrammingErrorsCancellationAndFailuresAfterCommitNeverRetry()
    {
        foreach (Exception error in new Exception[] { new NotSupportedException(), new OperationCanceledException() })
        {
            var harness = new Harness { Error = error };
            Assert.Same(error, await Record.ExceptionAsync(() => harness.Open(Request())));
            Assert.Equal(["Vulkan", "dispose"], harness.Calls);
        }
        var failure = new Harness { Available = "Vulkan", CommitError = new SurfaceUnavailableException("after commitment") };
        Assert.Same(failure.CommitError, await Record.ExceptionAsync(() => failure.Open(Request())));
        Assert.Equal(["Vulkan", "commit", "dispose"], failure.Calls);
    }

    private sealed class Harness : IPlayerHostFactory, IPlayerHost
    {
        internal readonly List<string> Calls = [], Log = [];
        internal PlayerCompatibility Initial = Approved;
        internal PlayerCompatibility? Second;
        internal int Reads;
        internal string? Available;
        internal bool Mismatch;
        internal Exception? Error, CommitError;

        internal Task<IPlayerHost> Open(PlayerShellRequest request, bool wpf = true) =>
            new PlayerShellSelection(wpf ? () => this : null, api => new Scope(this, api), Log.Add)
                .OpenAsync(new(null!), request, _ => Task.FromResult(++Reads == 1 ? Initial : Second ?? Initial), default).AsTask();

        private sealed class Scope(Harness owner, PlayerApi api) : IPlayerSurfaceProbe
        {
            public ValueTask<PlayerApi> PrepareAsync(CancellationToken token)
            {
                owner.Calls.Add(api.ToString());
                if (owner.Error != null) throw owner.Error;
                if (api.ToString() != owner.Available) throw new SurfaceUnavailableException("test");
                return new(owner.Mismatch ? PlayerApi.Auto : api);
            }
            public ValueTask<IPlayerHost> CommitAsync(PlayerLaunch launch, ReviewedGame admission, CancellationToken token)
            {
                Assert.Equal(Approved.Game, admission);
                owner.Calls.Add("commit");
                if (owner.CommitError != null) throw owner.CommitError;
                return new(owner);
            }
            public ValueTask DisposeAsync() { owner.Calls.Add("dispose"); return default; }
        }

        public ValueTask<IPlayerHost> CreateHostAsync(PlayerLaunch launch) { Calls.Add("Wpf"); return new(this); }
        public Task ShowAsync(CancellationToken token) => throw new InvalidOperationException();
        public Task WhenReleased => Task.CompletedTask;
        public Task CloseAsync() => throw new InvalidOperationException();
        public void ReloadPerformanceSettings() => throw new InvalidOperationException();
        public void ClearResourceCache() => throw new InvalidOperationException();
    }
}
