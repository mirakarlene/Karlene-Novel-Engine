// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using System.Windows;

namespace KNE;

internal static class PlayerRoles
{
#if KNE_PLAYER
    internal static async Task<int> VerifyAsync(ProjectInfo project)
    {
        try
        {
            var window = await GameWindow.CreateOwnedAsync(PlayerComposition.CreateSessions(),
                sessions => new GameWindow(project, StandalonePlayer.Saves(project), false, false, sessions));
            await window.CloseForProjectDeletionAsync();

            // Validate WPF resources above without showing the window. Only
            // this independent session runs init and the checkpoint roundtrip.
            await using var sessions = PlayerComposition.CreateSessions();
            await using var owner = sessions.Create(new(project, _ => { }), default);
            var session = owner.Session;
            await owner.RunAsync(session.StartAsync, default);
            var checkpoint = await session.GetCheckpointAsync();
            await session.RestoreAsync(checkpoint);
            using var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
            {
                project.Title, session.Story, Saves = StandalonePlayer.Current!.SavesDirectory(AppContext.BaseDirectory),
                SaveIdentity = checkpoint.ProjectPath
            }));
            return 0;
        }
        catch (Exception error)
        {
            using var output = new StreamWriter(Console.OpenStandardError()) { AutoFlush = true };
            output.WriteLine(error);
            return 1;
        }
    }

    internal static async Task RunGameAsync(LaunchSelection.Game role, ProjectInfo project, Action<GameWindow> adopt)
    {
        var player = await GameWindow.CreateOwnedAsync(PlayerComposition.CreateSessions(),
            sessions => new GameWindow(project, StandalonePlayer.Saves(project), false, true, sessions)
            { CountSystemLaunch = role.CountSystemLaunch });
        adopt(player);
        if (!EngineLaunch.PluginsEnabled) player.Title += " · Без плагинов";
        await player.ShowPreparedAsync();
    }
#else
    internal static async Task RunPlaytestAsync(LaunchSelection.Playtest role, Action<GameWindow> adopt,
        Func<GameWindow?> current, Action ready, CancellationToken token)
    {
        var area = Rect.Parse(role.WorkArea);
        var load = ProjectLoader.LoadProjectAsync(role.Project, token);
        var settingsTask = new UserSettingsStore().LoadAsync();
        await Task.WhenAll(load, settingsTask);
        if (token.IsCancellationRequested) return;
        var project = await load;
        var settings = await settingsTask;
        project.ApplicationPlugins = settings.ActiveApplicationPlugins.ToArray();
        project.DisabledApplicationPlugins = settings.DisabledApplicationPlugins.ToArray();
        project.PluginSandboxMode = settings.PluginSandboxMode;

        var player = await GameWindow.CreateOwnedAsync(PlayerComposition.CreateSessions(),
            sessions => new GameWindow(project, null, false, true, sessions));
        adopt(player);
        if (!EngineLaunch.PluginsEnabled) player.Title += " · Без плагинов";

        // A restart replaces the window, not the editor pipe. Resolve its
        // recipient for every command and cancel the reader if opening fails.
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        var controls = ReceivePlaytestCommandsAsync(current, lifetime.Token);
        try
        {
            if (!lifetime.IsCancellationRequested)
            {
                await player.ShowVmTestAsync(area, lifetime.Token);
                if (!lifetime.IsCancellationRequested) ready();
            }
        }
        catch
        {
            lifetime.Cancel();
            try { await controls; }
            catch (Exception cleanup) { System.Diagnostics.Trace.TraceError("Playtest pipe: {0}", cleanup); }
            throw;
        }
        await controls;
    }

    private static async Task ReceivePlaytestCommandsAsync(Func<GameWindow?> activePlayer, CancellationToken token)
    {
        using var input = new StreamReader(Console.OpenStandardInput());
        while (!token.IsCancellationRequested)
        {
            string? command;
            // Windows stdin can leave a read pending after cancellation. Stop
            // dispatching immediately, even when the editor still holds its pipe.
            try { command = await input.ReadLineAsync(token).AsTask().WaitAsync(token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (IOException) { command = null; }
            if (token.IsCancellationRequested) return;
            var window = activePlayer();
            // EOF means the editor closed, including an unexpected exit.
            if (command is null or "close")
            {
                if (window != null) await window.CloseForProjectDeletionAsync();
                return;
            }
            if (command == "performance") window?.ReloadPerformanceSettings();
            if (command == "clear-cache") window?.ClearResourceCache();
        }
    }
#endif
}
