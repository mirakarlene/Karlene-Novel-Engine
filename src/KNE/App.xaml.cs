// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Diagnostics;
using System.IO;
using System.Globalization;

namespace KNE
{
    public partial class App : Application
    {
        private EngineDiagnostics? diagnostics;
        private int players;

        // Keep the dispatcher alive while a cancelled system prompt or opening
        // still needs it. During restart the outgoing window can finish last.
        internal void OwnPlayer(GameWindow player)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            MainWindow = player;
            players++;
            player.Closed += Released;

            async void Released(object? sender, EventArgs args)
            {
                player.Closed -= Released;
                // The XAML Closed handler runs first and publishes the same task
                // awaited by the editor's project deletion path.
                try { await player.WhenReleased; }
                catch (Exception) { /* Window_Closed already reports cleanup failures. */ }
                if (--players == 0 && MainWindow is null or GameWindow && !Dispatcher.HasShutdownStarted)
                    Shutdown();
            }
        }

        private int recovering;
        private int pluginRecoveryQueued;
#if !KNE_PLAYER
        private FileStream? editorInstance;
#endif

        protected override async void OnStartup(StartupEventArgs e)
        {
            WineCompatibility.ApplyOverride(e.Args);
            if (LaunchSelection.DisablePlugins(e.Args))
                Environment.SetEnvironmentVariable(EngineLaunch.PluginsEnvironment, "1");
            var service = LaunchSelection.WpfService(e.Args);
            if (service is LaunchSelection.Recovery recovery)
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                try
                {
                    var journal = EngineDiagnostics.Read(recovery.Journal);
                    var report = journal.Failure ?? EngineDiagnostics.RecordUnexpectedExit(recovery.Journal, -1)!;
                    ShowRecovery(report, Path.ChangeExtension(recovery.Journal, ".txt"));
                }
                catch (Exception error)
                {
                    await ShowStartupErrorAsync("Не удалось прочитать отчёт о сбое движка. " + error.Message, "Ошибка диагностики");
                    Shutdown(1);
                }
                return;
            }
            if (service is LaunchSelection.Syntax)
            {
                int exitCode = Task.Run(SyntaxCheckWorker.RunAsync).GetAwaiter().GetResult();
                Shutdown(exitCode); return;
            }
            if (service is LaunchSelection.GameConsole console)
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                try { Shutdown(await GameTerminal.RunHelperAsync(console.Pipe, GameConsoleShortcut.Normalize(console.Shortcut))); }
                catch (Exception error) { Trace.TraceError("Game console: {0}", error); Shutdown(1); }
                return;
            }
            if (WineCompatibility.Enabled)
                System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
#if KNE_PLAYER
            ProjectInfo standaloneProject;
            try { standaloneProject = await StandalonePlayer.LoadAsync(); }
            catch (Exception error) { await ShowStartupErrorAsync(error.Message, "Ошибка запуска игры"); Shutdown(1); return; }
            if (LaunchSelection.VerifyPlayer(e.Args, LaunchSelection.Build.Player))
            {
                try
                {
                    ShutdownMode = ShutdownMode.OnExplicitShutdown;
                    var window = new GameWindow(standaloneProject, StandalonePlayer.Saves(standaloneProject));
                    await window.CloseForProjectDeletionAsync(); // Validate WPF resources without displaying a window.
                    await using (var sessions = PlayerComposition.CreateSessions())
                    {
                        await using var owner = sessions.Create(new(standaloneProject, _ => { }), default);
                        var session = owner.Session;
                        await owner.RunAsync(session.StartAsync, default);
                        var checkpoint = await session.GetCheckpointAsync(); await session.RestoreAsync(checkpoint);
                        using var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
                        output.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { standaloneProject.Title, session.Story, Saves = StandalonePlayer.Current!.SavesDirectory(AppContext.BaseDirectory), SaveIdentity = checkpoint.ProjectPath }));
                    }
                    Shutdown();
                }
                catch (Exception error) { using var output = new StreamWriter(Console.OpenStandardError()) { AutoFlush = true }; output.WriteLine(error); Shutdown(1); }
                return;
            }
#endif
            PluginFailure.Detected += PresentPluginFailure;
            DispatcherUnhandledException += (_, problem) =>
            {
                problem.Handled = true;
                if (Volatile.Read(ref pluginRecoveryQueued) != 0) return;
                PresentFailure(problem.Exception, "Необработанная ошибка интерфейса");
            };
            AppDomain.CurrentDomain.UnhandledException += (_, problem) =>
            {
                // The CLR will terminate this process. Persist now; the separate helper presents the report.
                diagnostics?.Report(problem.ExceptionObject as Exception ?? new Exception("Неизвестная ошибка фонового потока"), "Необработанная ошибка фонового потока");
            };
            TaskScheduler.UnobservedTaskException += (_, problem) =>
            {
                problem.SetObserved();
                if (!Dispatcher.HasShutdownStarted)
                    Dispatcher.BeginInvoke(new Action(() => PresentFailure(problem.Exception, "Необработанная ошибка задачи")));
            };
            try
            {
                using var process = Process.GetCurrentProcess();
                string directory = StandalonePlayer.DiagnosticsDirectory;
                diagnostics = new(Path.Combine(directory, $"engine-{process.Id}-{Guid.NewGuid():N}.json"), process.Id, process.StartTime.ToUniversalTime().Ticks, !EngineLaunch.PluginsEnabled);
                EngineDiagnostics.Current = diagnostics;
                if (WineCompatibility.Enabled) diagnostics.Record("Режим Wine/Proton", "Программный композитор WPF");
                try
                {
                    using (Process.Start(EngineLaunch.CreateStartInfo("--engine-watchdog", process.Id.ToString(CultureInfo.InvariantCulture), process.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture), diagnostics.SessionPath))) { }
                }
                catch (Exception helperError) { diagnostics.Record("Наблюдатель недоступен", helperError.Message); }
                base.OnStartup(e);
#if KNE_PLAYER
                OwnPlayer(new GameWindow(standaloneProject, StandalonePlayer.Saves(standaloneProject), preview: false,
                    deferOpeningBackground: true, sessions: PlayerComposition.CreateSessions())
                { CountSystemLaunch = ((LaunchSelection.Game)LaunchSelection.ForWindow(e.Args, LaunchSelection.Build.Player)).CountSystemLaunch });
#else
                if (LaunchSelection.ForWindow(e.Args, LaunchSelection.Build.Editor) is
                    LaunchSelection.Playtest(var projectPath, var workArea))
                {
                    await RunProjectPlaytestAsync(projectPath, Rect.Parse(workArea));
                    return;
                }
                var store = new UserSettingsStore();
                var preferences = store.LoadAsync();
                UserSettings? profile = null;
                try { profile = await preferences; }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
                { /* The editor reports settings errors through its normal loading screen. */ }
                editorInstance = EditorInstance.Enter(store.SettingsPath, profile?.Editor.AllowMultipleInstances == true);
                if (editorInstance == null)
                {
                    ShowDuplicateEditor(profile?.Theme ?? "kne");
                    return;
                }
                var editor = new MainWindow();
                MainWindow = editor;
                ShutdownMode = ShutdownMode.OnMainWindowClose;
                editor.PrepareStartup(preferences);
#endif
                if (!EngineLaunch.PluginsEnabled) MainWindow.Title += " · Без плагинов";
#if KNE_PLAYER
                await ((GameWindow)MainWindow).ShowPreparedAsync();
#else
                MainWindow.Show();
#endif
                diagnostics.Record("Интерфейс готов");
            }
            catch (Exception error) { PresentFailure(error, "Ошибка запуска движка"); }
        }

#if !KNE_PLAYER
        private async Task RunProjectPlaytestAsync(string path, Rect workArea)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            using var closed = new CancellationTokenSource();
            var load = ProjectLoader.LoadProjectAsync(path, closed.Token);
            var settingsTask = new UserSettingsStore().LoadAsync();
            await Task.WhenAll(load, settingsTask);
            var project = await load;
            var settings = await settingsTask;
            project.ApplicationPlugins = settings.ActiveApplicationPlugins.ToArray();
            project.DisabledApplicationPlugins = settings.DisabledApplicationPlugins.ToArray();
            project.PluginSandboxMode = settings.PluginSandboxMode;

            var player = new GameWindow(project, saves: null, preview: false, deferOpeningBackground: true,
                sessions: PlayerComposition.CreateSessions());
            OwnPlayer(player);
            if (!EngineLaunch.PluginsEnabled) player.Title += " · Без плагинов";
            // Restart can replace MainWindow while the editor still owns this process.
            void StopControls(object sender, ExitEventArgs args) => closed.Cancel();
            Exit += StopControls;
            try
            {
                var controls = ProjectPlaytest.ReceiveAsync(() => MainWindow as GameWindow, closed.Token);
                if (!closed.IsCancellationRequested)
                {
                    await player.ShowVmTestAsync(workArea, closed.Token);
                    if (!closed.IsCancellationRequested) diagnostics?.Record("Интерфейс готов");
                }
                await controls;
            }
            finally { Exit -= StopControls; }
        }

        private void ShowDuplicateEditor(string theme)
        {
            var message = new System.Windows.Controls.TextBlock
            {
                Text = "Ой, кажется KNE уже запущен. Пожалуйста закройте это окно",
                TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24), FontSize = 16
            };
            message.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "Editor.Text");
            MainWindow = new Window
            {
                Title = "Karlene Novel Engine", Width = 480, Height = 180, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, Content = message
            };
            EditorTheme.Apply(MainWindow, theme);
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow.Show();
        }
#endif

        private static async Task ShowStartupErrorAsync(string message, string title)
        {
            string theme = "kne";
            try { theme = (await new UserSettingsStore().LoadAsync()).Theme; }
            catch (Exception error) { Trace.TraceWarning("Startup palette: {0}", error.Message); }
            KneMessageBox.Show(null, message, title, image: MessageBoxImage.Error, theme: theme);
        }

        private void PresentPluginFailure(PluginFailureException error)
        {
            if (Dispatcher.HasShutdownStarted || Volatile.Read(ref recovering) != 0 || Interlocked.Exchange(ref pluginRecoveryQueued, 1) != 0) return;
            // Persist before dispatching: an unhandled plugin exception on another thread may terminate the CLR first.
            diagnostics?.Report(error, "Ошибка плагина");
            Dispatcher.BeginInvoke(new Action(() => PresentFailure(error, "Ошибка плагина")), System.Windows.Threading.DispatcherPriority.Send);
        }

        private void PresentFailure(Exception error, string kind)
        {
            if (Interlocked.Exchange(ref recovering, 1) != 0) { diagnostics?.Report(error, "Повторный сбой окна восстановления"); Shutdown(1); return; }
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var report = diagnostics?.Report(error, kind) ?? new EngineFailureReport(DateTimeOffset.UtcNow, kind, error.Message, error.GetType().FullName ?? "", error.ToString(),
                System.Runtime.InteropServices.RuntimeInformation.OSDescription, System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription, Environment.ProcessId, !EngineLaunch.PluginsEnabled, "Не открыт", GC.GetTotalMemory(false), []);
            if (diagnostics != null && diagnostics.PersistenceError == null)
            {
                try
                {
                    // Leave the damaged dispatcher and its timers/workers behind before presenting recovery.
                    using var recoveryProcess = Process.Start(EngineLaunch.RecoveryInfo(diagnostics.SessionPath))
                        ?? throw new IOException("Не удалось запустить окно восстановления.");
                    Shutdown(1); return;
                }
                catch (Exception launchError) { diagnostics.Record("Запуск окна восстановления недоступен", launchError.Message); }
            }
            foreach (Window window in Windows) { window.IsEnabled = false; window.Hide(); }
            ShowRecovery(report, diagnostics?.PersistenceError is { } persistenceError ? "Отчёт не сохранён: " + persistenceError : diagnostics?.ReportPath ?? "Отчёт не удалось сохранить");
        }

        private void ShowRecovery(EngineFailureReport report, string reportPath)
        {
            var recovery = new EngineRecoveryWindow(report, reportPath, action =>
            {
                if (action != EngineRecoveryAction.Close)
                {
#if !KNE_PLAYER
                    editorInstance?.Dispose();
#endif
                    using (Process.Start(EngineLaunch.RestartInfo(action == EngineRecoveryAction.RestartWithoutPlugins))) { }
                }
                Shutdown();
            });
            MainWindow = recovery;
            recovery.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
#if !KNE_PLAYER
            editorInstance?.Dispose();
#endif
            PluginFailure.Detected -= PresentPluginFailure;
            diagnostics?.Complete();
            EngineDiagnostics.Current = null;
            base.OnExit(e);
        }
    }
}
