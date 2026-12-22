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
        private bool abortingLaunch;

        // Keep the dispatcher alive while a cancelled system prompt or opening
        // still needs it. During restart the outgoing window can finish last.
        internal void OwnPlayer(GameWindow player)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            MainWindow = player;
            players++;
            player.AdoptReplacement = OwnPlayer;
            player.Closed += Released;

            async void Released(object? sender, EventArgs args)
            {
                player.Closed -= Released;
                player.AdoptReplacement = null;
                // The XAML Closed handler runs first and publishes the same task
                // awaited by the editor's project deletion path.
                try { await player.WhenReleased; }
                catch (Exception) { /* Window_Closed already reports cleanup failures. */ }
                if (--players != 0 || abortingLaunch || Dispatcher.HasShutdownStarted) return;
#if !KNE_PLAYER
                if (playtestLifetime != null)
                {
                    // The editor may still hold stdin open when the player closes
                    // its own window. Drain the role before stopping its dispatcher.
                    playtestLifetime.Cancel();
                    if (playtest != null)
                    {
                        try { await playtest; }
                        catch (Exception) { return; } // OnStartup owns recovery.
                    }
                }
#endif
                if (MainWindow is null or GameWindow && !Dispatcher.HasShutdownStarted) Shutdown();
            }
        }

        // Only the selected window role needs a shell. The shipped v1 host
        // cannot exclude dynamic registrations, so no second manifest scan,
        // device probe or script execution is needed before choosing WPF.
        private static PlayerRoles CreatePlayerRole() =>
            new(RoleShell<PlayerWindowFactory>.Select(PluginRole.Player, null, static () => new()).Factory);

        private int recovering;
        private int pluginRecoveryQueued;
#if !KNE_PLAYER
        private EditorRole? editorRole;
        private CancellationTokenSource? playtestLifetime;
        private Task? playtest;
#endif

        protected override async void OnStartup(StartupEventArgs e)
        {
            WineCompatibility.ApplyOverride(e.Args);
            if (LaunchSelection.DisablePlugins(e.Args))
                Environment.SetEnvironmentVariable(EngineLaunch.PluginsEnvironment, "1");
            var service = LaunchSelection.WpfService(e.Args);
            switch (service)
            {
                case LaunchSelection.Recovery recovery:
                    ShutdownMode = ShutdownMode.OnExplicitShutdown;
                    try
                    {
                        var (report, path) = ServiceRoles.ReadRecovery(recovery, EngineDiagnostics.Read,
                            static journal => EngineDiagnostics.RecordUnexpectedExit(journal, -1)!);
                        ShowRecovery(report, path);
                    }
                    catch (Exception error)
                    {
                        await ShowStartupErrorAsync("Не удалось прочитать отчёт о сбое движка. " + error.Message, "Ошибка диагностики");
                        Shutdown(1);
                    }
                    return;
                case LaunchSelection.Syntax:
                    Shutdown(ServiceRoles.RunSyntax(SyntaxCheckWorker.RunAsync));
                    return;
                case LaunchSelection.GameConsole console:
                    ShutdownMode = ShutdownMode.OnExplicitShutdown;
                    Shutdown(await ServiceRoles.RunConsoleAsync(console, GameTerminal.RunHelperAsync));
                    return;
                case null:
                    break;
                default:
                    throw new InvalidOperationException();
            }
            if (WineCompatibility.Enabled)
                System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
#if KNE_PLAYER
            ProjectInfo standaloneProject;
            try { standaloneProject = await StandalonePlayer.LoadAsync(); }
            catch (Exception error) { await ShowStartupErrorAsync(error.Message, "Ошибка запуска игры"); Shutdown(1); return; }
            if (LaunchSelection.VerifyPlayer(e.Args, LaunchSelection.Build.Player))
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Shutdown(await CreatePlayerRole().VerifyAsync(standaloneProject));
                return;
            }
#endif
            AttachFailureHandlers();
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
                var game = (LaunchSelection.Game)LaunchSelection.ForWindow(e.Args, LaunchSelection.Build.Player);
                await CreatePlayerRole().RunGameAsync(game, standaloneProject, OwnPlayer);
#else
                switch (LaunchSelection.ForWindow(e.Args, LaunchSelection.Build.Editor))
                {
                    case LaunchSelection.Playtest request:
                        ShutdownMode = ShutdownMode.OnExplicitShutdown;
                        playtestLifetime = new CancellationTokenSource();
                        playtest = CreatePlayerRole().RunPlaytestAsync(request, OwnPlayer, () => MainWindow as GameWindow,
                            () => diagnostics.Record("Интерфейс готов"), playtestLifetime.Token);
                        await playtest;
                        return;
                    case LaunchSelection.Editor:
                        editorRole = new EditorRole(RoleShell<EditorWindowFactory>.Select(
                            PluginRole.Editor, null, static () => new()).Factory);
                        if (!await editorRole.OpenAsync(AdoptEditor, ShowDuplicateEditor)) return;
                        break;
                    default:
                        throw new InvalidOperationException();
                }
#endif
                diagnostics.Record("Интерфейс готов");
            }
            catch (Exception error)
            {
                // Closing an adopted but unfinished player must not end the
                // dispatcher before recovery has a chance to present the error.
                abortingLaunch = true;
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                if (players > 0 && MainWindow is GameWindow player)
                {
                    try { await player.CloseForProjectDeletionAsync(); }
                    catch (Exception cleanup) { Trace.TraceError("Player cleanup: {0}", cleanup); }
                }
                PresentFailure(error, "Ошибка запуска движка");
            }
        }

        private void AttachFailureHandlers()
        {
            PluginFailure.Detected += PresentPluginFailure;
            DispatcherUnhandledException += OnDispatcherFailure;
            AppDomain.CurrentDomain.UnhandledException += OnProcessFailure;
            TaskScheduler.UnobservedTaskException += OnTaskFailure;
        }

        private void DetachFailureHandlers()
        {
            TaskScheduler.UnobservedTaskException -= OnTaskFailure;
            AppDomain.CurrentDomain.UnhandledException -= OnProcessFailure;
            DispatcherUnhandledException -= OnDispatcherFailure;
            PluginFailure.Detected -= PresentPluginFailure;
        }

        private void OnDispatcherFailure(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs problem)
        {
            problem.Handled = true;
            if (Volatile.Read(ref pluginRecoveryQueued) == 0)
                PresentFailure(problem.Exception, "Необработанная ошибка интерфейса");
        }

        private void OnProcessFailure(object sender, UnhandledExceptionEventArgs problem)
        {
            // The CLR will terminate this process. Persist now; the separate helper presents the report.
            diagnostics?.Report(problem.ExceptionObject as Exception ?? new Exception("Неизвестная ошибка фонового потока"), "Необработанная ошибка фонового потока");
        }

        private void OnTaskFailure(object? sender, UnobservedTaskExceptionEventArgs problem)
        {
            problem.SetObserved();
            if (!Dispatcher.HasShutdownStarted)
                Dispatcher.BeginInvoke(new Action(() => PresentFailure(problem.Exception, "Необработанная ошибка задачи")));
        }

#if !KNE_PLAYER
        private void AdoptEditor(MainWindow editor)
        {
            MainWindow = editor;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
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
                    editorRole?.Dispose();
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
            playtestLifetime?.Cancel();
            playtestLifetime?.Dispose();
            editorRole?.Dispose();
#endif
            DetachFailureHandlers();
            diagnostics?.Complete();
            EngineDiagnostics.Current = null;
            base.OnExit(e);
        }
    }
}
