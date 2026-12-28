// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.IO;

namespace KNE;

internal sealed class PlayerRoles(Func<PlayerLaunch, CancellationToken, ValueTask<IPlayerHost>> open)
{
#if KNE_PLAYER
    internal static async Task<int> VerifyAsync(ProjectInfo project, IPlayerHostFactory factory)
    {
        try
        {
#if KNE_LIDARA_HOST
            if (GameExtensionProfile.Matches(project, default))
                GameExtensionProfile.Demand(project, EngineLaunch.PluginsEnabled, default);
#endif
            var host = await factory.CreateHostAsync(new(project, Saves: StandalonePlayer.Saves(project), DeferBackground: false));
            await CloseAndReleaseAsync(host);

            // Resource verification never shows a host. Only this independent
            // session runs init and the checkpoint roundtrip.
            await using var sessions = factory.CreateSessions();
            await using var owner = sessions.Create(new(project, _ => { }), default);
            var session = owner.Session;
            await owner.RunAsync(session.StartAsync, default);
            var checkpoint = await session.GetCheckpointAsync();
            await session.RestoreAsync(checkpoint);
            using var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
            {
                project.Title, session.Story, Saves = StandalonePlayer.Current!.SavesDirectory(StandalonePlayer.InstallationDirectory),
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

    internal async Task RunGameAsync(LaunchSelection.Game role, ProjectInfo project, Action ready)
    {
        var host = await open(new(project, Saves: StandalonePlayer.Saves(project),
            CountSystemLaunch: role.CountSystemLaunch), default);
        try
        {
            await host.ShowAsync(default);
            if (!host.WhenReleased.IsCompleted) ready();
            await host.WhenReleased;
        }
        catch
        {
            await AbortAsync(host);
            throw;
        }
    }
#else
    internal async Task RunPlaytestAsync(LaunchSelection.Playtest role, Action ready, CancellationToken token)
    {
        using var input = new StreamReader(Console.OpenStandardInput());
        await RunPlaytestAsync(ct => LoadPlaytestAsync(role, new UserSettingsStore(), ct), input, ready, token);
    }

    internal static async Task<PlayerLaunch> LoadPlaytestAsync(LaunchSelection.Playtest role,
        UserSettingsStore store, CancellationToken token)
    {
        var load = ProjectLoader.LoadProjectAsync(role.Project, token);
        var settingsTask = store.LoadAsync();
        await Task.WhenAll(load, settingsTask);
        var project = await load;
        var settings = await settingsTask;
        project.ApplicationPlugins = settings.ActiveApplicationPlugins.ToArray();
        project.DisabledApplicationPlugins = settings.DisabledApplicationPlugins.ToArray();
        project.PluginSandboxMode = settings.PluginSandboxMode;
        return new(project, role.WorkArea, Preferences: new(settings.Editor.PlayerShell, settings.Editor.PlayerApi));
    }

    internal async Task RunPlaytestAsync(Func<CancellationToken, Task<PlayerLaunch>> load, TextReader input,
        Action ready, CancellationToken token)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        var target = new TaskCompletionSource<IPlayerHost>(TaskCreationOptions.RunContinuationsAsynchronously);
        IPlayerHost? host = null;
        bool closeRequested = false;
        // Observe EOF even during project loading. The reader must never
        // wait on adoption alone: a close behind a reload cancels loading.
        var controls = ReceiveAsync();
        try
        {
            if (!lifetime.IsCancellationRequested)
            {
                var launch = await load(lifetime.Token);
                lifetime.Token.ThrowIfCancellationRequested();
                host = await open(launch, lifetime.Token);
                target.SetResult(host);
                lifetime.Token.ThrowIfCancellationRequested();
                await host.ShowAsync(lifetime.Token);
                if (!lifetime.IsCancellationRequested && !host.WhenReleased.IsCompleted) ready();
                await Task.WhenAny(host.WhenReleased, controls);
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch
        {
            lifetime.Cancel();
            try { await controls; }
            catch (Exception cleanup) { Trace.TraceError("Playtest pipe: {0}", cleanup); }
            if (host != null && !closeRequested) await AbortAsync(host);
            throw;
        }

        // If the player closed itself, stdin may stay open indefinitely.
        // Conversely, editor shutdown must wait for the last outgoing owner.
        lifetime.Cancel();
        try { await controls; }
        finally
        {
            // Creation itself may have finished after the reader stopped.
            if (host != null && !closeRequested)
                await CloseAndReleaseAsync(host);
        }

        async Task ReceiveAsync()
        {
            var stop = lifetime.Token;
            try
            {
                // These are level-triggered notifications. Coalesce repeats before
                // adoption, retaining the order of the first request of each kind.
                var waiting = new List<string>(2);
                while (!stop.IsCancellationRequested)
                {
                    string? command;
                    try
                    {
                        // Only one outstanding Windows pipe read, even when adoption
                        // wins the race. Cancellation need not abort the OS read.
                        var read = input.ReadLineAsync(stop).AsTask();
                        if (waiting.Count != 0 && await Task.WhenAny(read, target.Task).WaitAsync(stop) == target.Task)
                            Flush();
                        command = await read.WaitAsync(stop);
                    }
                    catch (IOException) { return; }
                    if (command is null or "close") return;
                    if (command is not ("performance" or "clear-cache")) continue;
                    if (!waiting.Contains(command)) waiting.Add(command);
                    if (target.Task.IsCompletedSuccessfully) Flush();
                }

                void Flush()
                {
                    var recipient = target.Task.Result;
                    foreach (var command in waiting)
                    {
                        stop.ThrowIfCancellationRequested();
                        if (recipient.WhenReleased.IsCompleted) return;
                        if (command == "performance") recipient.ReloadPerformanceSettings();
                        else recipient.ClearResourceCache();
                    }
                    waiting.Clear();
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            finally
            {
                lifetime.Cancel();
                // A window can already be waiting for its first presentation.
                // Signal close here, without waiting for ShowAsync to return.
                if (host != null)
                {
                    closeRequested = true;
                    await CloseAndReleaseAsync(host);
                }
            }
        }
    }
#endif

    private static async Task CloseAndReleaseAsync(IPlayerHost host)
    {
        try
        {
            if (!host.WhenReleased.IsCompleted) await host.CloseAsync();
        }
        finally { await host.WhenReleased; }
    }

    private static async Task AbortAsync(IPlayerHost host)
    {
        // Keep the original launch exception for recovery even if cleanup fails.
        try { await CloseAndReleaseAsync(host); }
        catch (Exception cleanup) { Trace.TraceError("Player cleanup: {0}", cleanup); }
    }
}
