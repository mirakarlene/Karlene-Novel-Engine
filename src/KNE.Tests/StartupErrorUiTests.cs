// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Xunit;

namespace KNE.Tests;

[Trait("Category", "Integration")]
public sealed class StartupErrorUiTests
{
    [Fact]
    public async Task EditorPlaytest_UsesItsOwnPlayerAndClosesWhenEditorPipeCloses()
    {
        using var fixture = new TempProject();
        var fixtureProject = await fixture.LoadAsync();
        var start = ProjectPlaytest.CreateStartInfo(fixtureProject.Path, new Rect(0, 0, 1024, 768));
        start.WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden;
        start.Environment[EngineLaunch.PluginsEnvironment] = "1";
        using var player = System.Diagnostics.Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        string path = Path.Combine(fixtureProject.Path, RuntimeStartupLog.FileName);
        try
        {
            string log = "";
            while (!log.Contains(" Готово", StringComparison.Ordinal))
            {
                Assert.False(player.HasExited);
                await Task.Delay(30, timeout.Token);
                if (!File.Exists(path)) continue;
                try { log = await File.ReadAllTextAsync(path, timeout.Token); }
                catch (IOException) { }
            }
            Assert.Contains($"Плеер PID {player.Id} ", log);
            Assert.Contains("суммарный рабочий набор", log);
            player.StandardInput.Close();
            await player.WaitForExitAsync(timeout.Token);
            Assert.Equal(0, player.ExitCode);
        }
        finally { if (!player.HasExited) player.Kill(entireProcessTree: true); }
    }

    [Fact]
    public async Task SlowOpeningShowsTheLoadingScreenBeforeEnablingTheMenu()
    {
        using var fixture = new TempProject();
        var project = await fixture.LoadAsync();
        await Sta(async () =>
        {
            var window = new GameWindow(project);
            var preparation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            typeof(GameWindow).GetField("openingPreparation", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, preparation.Task);
            var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.IsVisibleChanged += (_, e) => { if (e.NewValue is true) shown.TrySetResult(); };
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            try
            {
                var opening = window.ShowPreparedAsync(limit.Token);
                await shown.Task.WaitAsync(limit.Token);
                Assert.False(preparation.Task.IsCompleted);
                Assert.True(Find<Border>(window, "StartupSplash").IsVisible);
                Assert.False(Find<Border>(window, "MenuOverlay").IsVisible);
                preparation.SetResult();
                await opening;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.False(Find<Border>(window, "StartupSplash").IsVisible);
                Assert.True(Find<Border>(window, "MenuOverlay").IsVisible);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public async Task StartupLog_ReplacesPreviousRunAndIgnoresItsLateEntries()
    {
        using var fixture = new TempProject();
        var project = await fixture.LoadAsync();
        string path = fixture.Write(RuntimeStartupLog.FileName, "old output");
        var first = RuntimeStartupLog.Start(project, null, false)!;
        var unfinished = first.Stage("old stage")!;
        var second = RuntimeStartupLog.Start(project, null, false)!;
        unfinished.Dispose();
        second.Finish("finished newest run");
        string content = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain("old output", content);
        Assert.DoesNotContain("old stage", content);
        Assert.Contains("finished newest run", content);
        Assert.Single(content.Split('\n'), line => line.Contains("Старт рантайма", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DiagnosticWindowWaitsForStartupWorkerAndOpensWithDiagnostics()
    {
        using var fixture = new TempProject();
        await PerformanceSettingsStore.SaveProjectAsync(fixture.ProjectPath,
            new() { DebugMode = true, ConsoleMode = "embedded", RenderDiagnostics = true });
        var project = await fixture.LoadAsync();
        await Sta(async () =>
        {
            var window = new GameWindow(project);
            try
            {
                var preparation = typeof(GameWindow).GetField("openingPreparation", BindingFlags.Instance | BindingFlags.NonPublic)!;
                bool visibleDuringPreparation = false;
                window.IsVisibleChanged += (_, args) =>
                    visibleDuringPreparation |= args.NewValue is true && preparation.GetValue(window) is Task { IsCompleted: false };
                await window.ShowPreparedAsync();
                await Dispatcher.Yield(DispatcherPriority.Background);
                Assert.False(visibleDuringPreparation);
                Assert.True(window.IsVisible);
                Assert.Equal(Visibility.Visible, Find<Border>(window, "DebugOverlay").Visibility);
                Assert.Contains("Прокси в проекте", ((TextBlock)typeof(GameWindow)
                    .GetField("performanceText", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!).Text);
                Assert.Equal(Visibility.Visible, Find<Border>(window, "MenuOverlay").Visibility);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public async Task StartupPermissionUsesSeparateDialogWhileGameWindowIsHidden()
    {
        using var fixture = new TempProject();
        var project = await fixture.LoadAsync();
        await Sta(async () =>
        {
            var editor = new Window { Width = 480, Height = 360, ShowInTaskbar = false };
            editor.Show();
            var game = new GameWindow(project) { Owner = editor };
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            var preparation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            typeof(GameWindow).GetField("openingPreparation", privateInstance)!.SetValue(game, preparation.Task);
            var answered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
            watch.Tick += (_, _) =>
            {
                if (editor.OwnedWindows.OfType<KneMessageBox>().FirstOrDefault() is not { IsVisible: true } prompt) return;
                watch.Stop();
                try
                {
                    Assert.False(game.IsVisible);
                    Assert.Equal("Разрешение игрока", prompt.Title);
                    var no = ((Panel)((Panel)prompt.Content).Children[^1]).Children.OfType<Button>().Single(button => button.IsDefault);
                    Assert.Equal("Нет", no.Content);
                    no.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    answered.TrySetResult();
                }
                catch (Exception ex) { prompt.Close(); answered.TrySetException(ex); }
            };
            watch.Start();
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var opening = game.ShowPreparedAsync(timeout.Token);
                var permission = (Task<bool>)typeof(GameWindow).GetMethod("ConfirmSystemRequestAsync", privateInstance)!
                    .Invoke(game, ["Разрешение игрока", "Разрешить доступ к файлам?", timeout.Token])!;
                Assert.False(await permission);
                await answered.Task.WaitAsync(TimeSpan.FromSeconds(1));
                Assert.False(game.IsVisible);
                preparation.SetResult();
                await opening;
                await Dispatcher.Yield(DispatcherPriority.Background);
                Assert.True(game.IsVisible);
                Assert.False(Find<Border>(game, "StartupErrorOverlay").IsVisible, Find<TextBox>(game, "StartupErrorMessage").Text);
                Assert.Equal(Visibility.Visible, Find<Border>(game, "MenuOverlay").Visibility);
            }
            finally { watch.Stop(); game.Close(); editor.Close(); }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DuplicateMain_ReplacesMainMenuWithError_AndReportsSourceLocations(bool sameFile)
    {
        using var fixture = new TempProject();
        fixture.Write("game/scenes/main.krl", sameFile
            ? "function main() end\nfunction main() end"
            : "function main() end");
        if (!sameFile) fixture.Write("game/scenes/other.lua", "function main() end");
        var project = await fixture.LoadAsync();
        await Sta(async () =>
        {
            var window = new GameWindow(project);
            try
            {
                await window.ShowPreparedAsync();
                AssertErrorScreen(window);
                string message = Find<TextBox>(window, "StartupErrorMessage").Text;
                Assert.Contains("main", message);
                Assert.Contains("game/scenes/main.krl", message.Replace('\\', '/'));
                if (!sameFile) Assert.Contains("game/scenes/other.lua", message.Replace('\\', '/'));
                else { Assert.Contains(":1", message); Assert.Contains(":2", message); }
                Assert.Empty(Find<TextBlock>(window, "ConsoleOutput").Text);
            }
            finally { window.Close(); }
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MissingMain_ReplacesMainMenuWithErrorBeforeExecutingProjectCode(bool mainMenu)
    {
        using var fixture = new TempProject();
        fixture.Write("game/scenes/main.krl", "function chapter() end");
        fixture.Write("game/scripts/gamelogic.lua", "error('INIT_MUST_NOT_RUN')");
        fixture.Write("engine/game.json", mainMenu ? "{\"main_menu\":true}" : "{\"main_menu\":false}");
        var project = await fixture.LoadAsync();
        await Sta(async () =>
        {
            var window = new GameWindow(project);
            try
            {
                await window.ShowPreparedAsync();
                AssertErrorScreen(window);
                Assert.Contains("main", Find<TextBox>(window, "StartupErrorMessage").Text);
                Assert.DoesNotContain("INIT_MUST_NOT_RUN", Find<TextBox>(window, "StartupErrorMessage").Text);
            }
            finally { window.Close(); }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RuntimeStartupFailure_ReplacesGameWithPersistentError_WithoutSaving(bool initializerFails)
    {
        using var fixture = new TempProject();
        fixture.Write("game/scenes/main.krl", initializerFails
            ? "function main() d(nil, 'should not appear') end"
            : "function main() error('STARTUP_FAILURE_MARKER') end");
        fixture.Write("game/scripts/gamelogic.lua", initializerFails ? "error('STARTUP_FAILURE_MARKER')" : "player_name = 'Игрок'");
        var project = await fixture.LoadAsync();
        await Sta(async () =>
        {
            var store = new GameSaveStore(project.Path);
            var window = new GameWindow(project, store);
            try
            {
                await window.ShowPreparedAsync();
                if (!initializerFails)
                {
                    Assert.Equal(Visibility.Collapsed, Find<Border>(window, "StartupErrorOverlay").Visibility);
                    await InvokeTask(window, "StartGameAsync");
                }
                AssertErrorScreen(window);
                Assert.Contains("STARTUP_FAILURE_MARKER", Find<TextBox>(window, "StartupErrorMessage").Text);
                Invoke(window, "RenderOutput");
                AssertErrorScreen(window);
                Assert.False(store.Exists("auto"));
                Assert.False(store.Exists("quick"));
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public async Task PreparedOpening_RunsOrderedInitializersBeforeShowingAndUsesTheirWorkerOnStart()
    {
        using var fixture = new TempProject();
        fixture.Write("game/scenes/main.krl", "function main() d(nil, init_order); d(nil, 'second') end");
        fixture.Write("game/scripts/gamelogic.lua", "init_order = init_order .. 'middle '");
        fixture.Write("first.lua", "init(-1) init_order = 'first '");
        fixture.Write("last.lua", "init(2) init_order = init_order .. 'last'; print('INITIALIZED')");
        await PerformanceSettingsStore.SaveProjectAsync(fixture.ProjectPath, new() { LoadingIndicator = true });
        var project = await fixture.LoadAsync();
        await Sta(async () =>
        {
            var window = new GameWindow(project, new GameSaveStore(project.Path).WithInstantDialogue());
            try
            {
                int? preparedPidAtShow = null;
                var prepared = typeof(GameWindow).GetField("preparedSession", BindingFlags.Instance | BindingFlags.NonPublic)!;
                window.IsVisibleChanged += (_, args) =>
                {
                    if (args.NewValue is true)
                        preparedPidAtShow = (prepared.GetValue(window) as ProcessGameSession)?.WorkerProcessId;
                };
                await window.ShowPreparedAsync();
                Assert.NotNull(preparedPidAtShow);
                Assert.Equal(Visibility.Visible, Find<Border>(window, "MenuOverlay").Visibility);
                var startup = await File.ReadAllLinesAsync(Path.Combine(project.Path, RuntimeStartupLog.FileName));
                Assert.Collection(startup.Where(line => line.Contains("Готово", StringComparison.Ordinal)),
                    line => Assert.Matches(@"\d\d:\d\d\.\d{3} Готово$", line));
                Assert.Contains(startup, line => line.Contains("выполнение скриптов в порядке init", StringComparison.Ordinal));
                Assert.Contains(startup, line => line.Contains("предварительная компиляция сцен", StringComparison.Ordinal));
                Assert.Contains(startup, line => line.Contains("предзагрузка стартовых ресурсов", StringComparison.Ordinal));
                Assert.Contains(startup, line => line.Contains("WPF · создание окна", StringComparison.Ordinal));
                Assert.Single(startup, line => line.Contains("NLua / KeraLua", StringComparison.Ordinal));
                Assert.DoesNotContain(startup, line => line.Contains("GC · сборка", StringComparison.Ordinal));
                Assert.Contains(startup, line => line.Contains("IPC · inspect_opening", StringComparison.Ordinal));
                Assert.Contains(startup, line => line.Contains("Диск · чтение project.json", StringComparison.Ordinal));
                Assert.Contains("Первый экран", startup);
                Assert.Contains(startup, line => line.Contains("суммарный рабочий набор", StringComparison.Ordinal));
                Assert.All(startup, line => Assert.InRange(line.Length, 0, 110));
                Assert.Contains(ProjectLoader.EnumerateFiles(project.Path, CancellationToken.None).Files,
                    file => Path.GetFileName(file) == RuntimeStartupLog.FileName);
                Assert.Equal(Visibility.Collapsed, Find<Border>(window, "StartupErrorOverlay").Visibility);
                Assert.Empty(Find<TextBlock>(window, "DialogueText").Text);
                var notice = Find<Border>(window, "NoticePanel");
                bool showedBusyNotice = false;
                notice.IsVisibleChanged += (_, args) => showedBusyNotice |= args.NewValue is true;
                await InvokeTask(window, "StartGameAsync");
                var runtime = (ProcessGameSession)typeof(GameWindow).GetField("runtime", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
                Assert.Equal(preparedPidAtShow, runtime.WorkerProcessId);
                Assert.Equal(Visibility.Collapsed, Find<Border>(window, "MenuOverlay").Visibility);
                Assert.Equal(Visibility.Collapsed, Find<Border>(window, "StartupErrorOverlay").Visibility);
                Assert.Equal("first middle last", Find<TextBlock>(window, "DialogueText").Text);
                Assert.Single(Find<TextBlock>(window, "ConsoleOutput").Text.Split('\n'), line => line.Trim() == "INITIALIZED");
                await window.ContinueDialogueAsync();
                Assert.Equal("second", Find<TextBlock>(window, "DialogueText").Text);
                Assert.False(showedBusyNotice);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public async Task StartupLog_SortsEachTreeAndKeepsChildStagesUnderTheirParent()
    {
        using var fixture = new TempProject();
        var log = RuntimeStartupLog.Start(await fixture.LoadAsync(), null, false)!;
        using (var after = log.Stage("Долгая операция")!)
        {
            using (log.Stage("Завершилась первой")) { }
            using (after.Children.Stage("Дочерняя операция")) { }
        }
        log.Finish("Готово");
        var lines = await File.ReadAllLinesAsync(Path.Combine(fixture.ProjectPath, RuntimeStartupLog.FileName));
        int parent = Array.FindIndex(lines, line => line.Contains("Долгая операция"));
        Assert.StartsWith("└─ ", lines[parent + 1]);
        Assert.Contains("Дочерняя операция", lines[parent + 1]);
        Assert.Contains("Завершилась первой", lines[parent + 2]);
    }

    [Theory]
    [InlineData(null, true, false, true)]
    [InlineData(true, true, false, true)]
    [InlineData(false, false, false, true)]
    [InlineData(false, true, false, false)]
    [InlineData(null, false, true, false)]
    public async Task StartupLog_RespectsReleaseOptOutAndPreservesAuthoringLogs(bool? testBuild, bool optOut, bool preview, bool expected)
    {
        using var fixture = new TempProject();
        var project = await fixture.LoadAsync();
        project.Engine.Performance.DisableReleaseStartupLog = optOut;
        PlayerManifest? player = testBuild is bool test ? new("game", "Title", "local", "portable", "", "", "1.0.0", TestBuild: test) : null;
        var log = RuntimeStartupLog.Start(project, player, preview);
        Assert.Equal(expected, log != null);
        Assert.Equal(expected, File.Exists(Path.Combine(project.Path, RuntimeStartupLog.FileName)));
    }

    [Fact]
    public async Task UnavailableStorage_WarnsAtStartupAndContinuesPastNamedSave()
    {
        using var fixture = new TempProject();
        string conflict = fixture.Write("unavailable-saves", "existing data");
        await PerformanceSettingsStore.SaveProjectAsync(fixture.ProjectPath, new() { SavesPath = "unavailable-saves", PersistentLocation = "saves" });
        fixture.Write("game/scenes/main.krl", "function main() save_named('chapter'); d(nil, 'story continues') end");
        var project = await fixture.LoadAsync();
        await Sta(async () =>
        {
            var window = new GameWindow(project);
            try
            {
                await window.ShowPreparedAsync();
                Assert.Equal(Visibility.Visible, Find<Border>(window, "NoticePanel").Visibility);
                Assert.Contains("папку сохранений", Find<TextBlock>(window, "NoticeText").Text);
                await InvokeTask(window, "StartGameAsync");
                Assert.Equal(Visibility.Collapsed, Find<Border>(window, "StartupErrorOverlay").Visibility);
                Assert.Equal("story continues", Find<TextBlock>(window, "DialogueText").Text);
                Assert.False(Find<Button>(window, "SaveButton").IsEnabled);
                Assert.Equal("existing data", File.ReadAllText(conflict));
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public async Task StartupError_BlocksHotkeysMenuAndSaveActions_AndKeepsExitAvailable()
    {
        using var fixture = new TempProject();
        fixture.Write("game/scenes/main.krl", "function chapter() end");
        var project = await fixture.LoadAsync();
        project.Engine.Game.DebugEnabled = true;
        await Sta(async () =>
        {
            using var source = new HwndSource(new HwndSourceParameters("KNE error keyboard test") { Width = 1, Height = 1, WindowStyle = 0 });
            var store = new GameSaveStore(project.Path);
            var window = new GameWindow(project, store);
            bool closed = false;
            window.Closed += (_, _) => closed = true;
            try
            {
                await window.ShowPreparedAsync();
                string message = Find<TextBox>(window, "StartupErrorMessage").Text;
                foreach (Key key in new[] { Key.F3, Key.Escape, Key.Space, Key.F11 })
                {
                    var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                    window.RaiseEvent(args);
                    Assert.True(args.Handled);
                    AssertErrorScreen(window);
                }
                foreach (string name in new[] { "StartButton", "ResumeButton", "PauseButton", "SaveButton", "SaveSelectedButton" })
                    Find<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Invoke(window, "ShowMenu");
                Invoke(window, "ShowGameplay");
                Invoke(window, "GoBackScreen");
                await InvokeTask(window, "ShowSaveBrowserAsync");
                await InvokeTask(window, "StartGameAsync");
                Invoke(window, "RenderOutput");
                AssertErrorScreen(window);
                Assert.Equal(message, Find<TextBox>(window, "StartupErrorMessage").Text);
                Assert.False(store.Exists("auto")); Assert.False(store.Exists("quick"));
                Assert.False(File.Exists(Path.Combine(store.DirectoryPath, "preferences.json")));
                Find<Button>(window, "StartupErrorExitButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(closed);
            }
            finally { if (!closed) window.Close(); }
        });
    }

    private static void AssertErrorScreen(GameWindow window)
    {
        Assert.Equal(Visibility.Visible, Find<Border>(window, "StartupErrorOverlay").Visibility);
        Assert.Equal(Visibility.Collapsed, Find<Grid>(window, "SceneArea").Visibility);
        Assert.Equal(Visibility.Collapsed, Find<Border>(window, "MenuOverlay").Visibility);
        Assert.Equal(Visibility.Collapsed, Find<StackPanel>(window, "GameControls").Visibility);
        Assert.Equal(Visibility.Collapsed, Find<Border>(window, "DebugOverlay").Visibility);
        Assert.Equal(Visibility.Collapsed, Find<Border>(window, "NoticePanel").Visibility);
        Assert.Empty(Find<Canvas>(window, "ScreenCanvas").Children);
        Assert.False(Find<Button>(window, "StartButton").IsEnabled);
        Assert.False(window.CanContinueDialogue);
        Assert.False(Find<TextBox>(window, "CommandInput").IsEnabled);
        Assert.True(Find<Button>(window, "StartupErrorExitButton").IsEnabled);
        var backdrop = Find<AnimatedBackground>(window, "AnimatedBackdrop"); double phase = backdrop.Phase; backdrop.Step(.05); Assert.Equal(phase, backdrop.Phase);
        Assert.False(string.IsNullOrWhiteSpace(Find<TextBox>(window, "StartupErrorMessage").Text));
    }

    private static T Find<T>(GameWindow window, string name) => (T)window.FindName(name);
    private static void Invoke(GameWindow window, string method) => typeof(GameWindow).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, null);
    private static Task InvokeTask(GameWindow window, string method) => (Task)typeof(GameWindow).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, null)!;

    private static Task Sta(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try { await action(); completion.TrySetResult(); }
                catch (Exception ex) { completion.TrySetException(ex); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(25));
    }
}
