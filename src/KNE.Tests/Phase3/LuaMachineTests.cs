// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Xunit;

namespace KNE.Tests.Phase3;

public sealed class LuaMachineTests
{
    [Fact]
    public void ReplacingMachineDetachesBeforeClosingEvenWhenHandlerThrows()
    {
        var seen = new List<string>();
        using var first = LuaMachine.Create();
        using var second = LuaMachine.Create();
        using var rejected = LuaMachine.Create();
        first["id"] = "one";
        second["id"] = "two";
        LuaMachine active = first;
        using var executor = new LuaStoryExecutor(new(), () => { }, () => "", (_, _, _) => false,
            (_, _) => throw new NotSupportedException(), () =>
            {
                seen.Add((string)active["id"]);
                if (active == second) throw new InvalidOperationException("detach");
            });
        executor.Replace(first);
        executor.Replace(second);
        Assert.Throws<ObjectDisposedException>(() => first["id"]);
        active = second;
        Assert.Throws<InvalidOperationException>(() => executor.Replace(rejected));
        Assert.Null(executor.Machine);
        Assert.Throws<ObjectDisposedException>(() => second["id"]);
        Assert.Throws<ObjectDisposedException>(() => rejected["id"]);
        Assert.Equal(["one", "two"], seen);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HookStopsLuaAndKeepsCancellationDistinctFromTimeout(bool cancel)
    {
        using var vm = LuaMachine.Create();
        var budget = new LuaExecutionBudget();
        using var source = new CancellationTokenSource();
        budget.Begin(TimeSpan.FromMinutes(1), source.Token);
        vm.Register(budget, nameof(budget.ShouldStop), "kne_should_stop", guarded: true);
        vm.DoString("function kne_should_publish_variables() return false end", "host");
        vm.InstallHook();
        if (cancel) source.Cancel();
        else budget.Begin(TimeSpan.Zero, source.Token);
        // Keep a finite bound even if a future regression disables the hook.
        var error = Assert.Throws<NLua.Exceptions.LuaScriptException>(() =>
            vm.DoString("local n=0 for i=1,100000 do n=n+i end", "@loop.lua"));
        Assert.Contains("KNE_EXECUTION_CANCELLED", error.Message);
        if (cancel)
            Assert.Equal(source.Token, Assert.Throws<OperationCanceledException>(() => budget.TranslateStop(error)).CancellationToken);
        else
            Assert.Same(error, budget.TranslateStop(error).InnerException);
    }

    internal const string Consumer = """"
        using KNE;
        using System.Text.Json;

        var source = JsonSerializer.Deserialize<Source>(File.ReadAllText("program.json"))!;
        var program = new StoryProgram(source.Functions, source.Initialization, source.EntryPath,
            null, "", false, false, "B", source);
        using var vm = LuaMachine.Create();
        vm["kne_seed"] = 1729;
        vm["kne_interactive"] = true;
        vm["kne_max_async_tasks"] = 16;
        vm.Register(source, nameof(Source.Load), "kne_scene_code_result", true);
        vm.Register(source, nameof(Source.Choice), "kne_prepare_choice", true);
        vm.Register(source, nameof(Source.Input), "kne_prepare_input", true);
        vm.InstallBase();
        vm.InstallScheduler();
        vm.InstallNarrative();
        vm.InstallTextInput();
        vm.InstallChoices();
        // These are host services only. The real scheduler owns scene calls,
        // timeout selection, yields and the transition to the graph chapter.
        vm.DoString("""
            persistent = {}
            local function noop() end
            local function ok() return "" end
            kne_scene_enter, kne_scene_check_call, kne_validate_end, kne_script_api = ok, ok, ok, ok
            kne_scene_select, kne_scene_restore, kne_scene_exit, kne_scene_leave = noop, noop, noop, noop
            kne_scene_present, kne_transition_pending, kne_record_history_choice = noop, noop, noop
            kne_scene_release, kne_scene_retain, kne_record_script_context = noop, noop, noop
            kne_should_stop = function() return false end
            kne_should_publish_variables, kne_error_snapshot_needed = kne_should_stop, kne_should_stop
            kne_record_script_error = function(_,_,_,message) error(message) end
            kne_inline_text = function(t) return t end
            kne_dialogue_speed = function() return -1 end
            kne_prepare_dialogue = function(s) return {[0]=s,"","",""} end
            kne_prepare_inline_dialogue = function(t) return {[0]="","1",t,"final","0","0"} end
            """, "B host");
        vm.InstallShaders();
        vm.InstallHook();
        vm.DeclareSceneFunctions(program, default);
        vm.InitializeScripts(program);
        vm.Preload(program, default);
        if (!vm.Start(program, false, true, name => Check(name == "main"))) throw new Exception();
        LuaStoryEvent Next(double seconds = 0) =>
            vm.Resume((item, _) => item, seconds: seconds, tick: seconds > 0);
        var choice = Next();
        Check(choice.Kind == "choice" && choice.Options.SequenceEqual(new[]{"", "Дальше"}));
        Check(Convert.ToInt32(vm["state.roll"]) == 842);
        Check(Next(1.75).Kind == "choice" && Next(0.25).Kind == "input");
        vm["state.answer"] = "Мира";
        Check(Next().Text == "Lua:2:Мира" && (string)vm["persistent.last"] == "Мира");
        var graph = Next();
        Check(graph.Text == "Граф" && graph.File.EndsWith("chapter.knegraph"));
        Check(Next().Kind == "completed");
        Console.WriteLine(typeof(LuaMachine).Assembly.GetName().Name);

        static void Check(bool condition, [System.Runtime.CompilerServices.CallerArgumentExpression("condition")] string? expression = null)
        {
            if (!condition) throw new Exception(expression);
        }

        sealed record Source(StoryFunction[] Functions, string[] Initialization, string EntryPath,
            Dictionary<string,string> Chunks, string Entry) : IStoryProgramSource
        {
            public string[] Load(string path) => [SceneCode(path), ""];
            public string[] Input(string json) => [json, ""];
            public string[] Choice(string json)
            {
                using var document = JsonDocument.Parse(json);
                var value = document.RootElement;
                var timer = value.GetProperty("timer");
                var options = value.GetProperty("options");
                return ["", "[]", timer.GetProperty("seconds").ToString(), timer.GetProperty("default_option").ToString(),
                    "bar", options.GetArrayLength().ToString(), .. options.EnumerateArray().Select(o => o.GetProperty("text").ToString()),
                    value.GetProperty("prompt").ToString(), "dialogue", "left"];
            }
            public IEnumerable<string> OpeningScenes() => [EntryPath];
            public string PreMenuPath() => throw new NotSupportedException();
            public string EntryFunction(string path, bool preMenu) => Entry;
            public string ChunkPath(string path) => path;
            public string SceneCode(string path) => Chunks[path];
            public string SubsystemCode(string path) => throw new NotSupportedException();
            public FrameIdentity? ResolveFrame(string? file, int? line, string? node, int? functionLine, string? key) => null;
        }
        """";

    [Fact]
    public void SeparateMachinesKeepUtf8AndReleaseHandlesIndependently()
    {
        using var first = LuaMachine.Create();
        using var second = LuaMachine.Create();
        first["value"] = "Привет 🌙";
        using (var read = first.LoadString("return value", "@глава"))
            Assert.Equal("Привет 🌙", Assert.Single(read.Call()));
        Assert.Null(second["value"]);
        first.Dispose();
        first.Dispose();
        Assert.Throws<ObjectDisposedException>(() => first.DoString("return value", "closed"));
        Assert.Equal("月", Assert.Single(second.DoString("return '月'", "open")));
    }

    [Fact]
    public void InitializationFailureDoesNotPublishPartialMachine()
    {
        var stages = new List<string>();
        Assert.Throws<InvalidOperationException>(() => LuaMachine.Create(stage =>
        {
            stages.Add(stage);
            return stages.Count == 1 ? null : throw new InvalidOperationException("trace");
        }));
        Assert.Equal(2, stages.Count);
        using var next = LuaMachine.Create();
        Assert.Equal("Lua 5.4", next["_VERSION"]);
    }
}
