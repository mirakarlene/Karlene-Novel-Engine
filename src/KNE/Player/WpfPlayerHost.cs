// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Windows;

namespace KNE;

// A restart reuses the window factory, never the role factory. Keeping these
// separate prevents GameWindow from acquiring a dependency on launch policy.
internal sealed class WpfPlayerHostFactory : IPlayerHostFactory
{
    private readonly PlayerWindowFactory windows = new();

    public async ValueTask<IPlayerHost> CreateHostAsync(PlayerLaunch launch)
    {
        var app = Application.Current ?? throw new InvalidOperationException("WPF application required.");
        Rect? area = launch.WorkArea == null ? null : Rect.Parse(launch.WorkArea);
        var window = await windows.CreateAsync(launch.Project, launch.Saves,
            deferBackground: launch.DeferBackground, countLaunch: launch.CountSystemLaunch);
        return new WpfPlayerHost(app, window, area);
    }

#if KNE_PLAYER
    public PlayerSessions CreateSessions() => windows.Sessions();
#endif
}

internal sealed class WpfPlayerHost : IPlayerHost
{
    private readonly Application app;
    private readonly Rect? area;
    private readonly HashSet<GameWindow> windows = [];
    private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal WpfPlayerHost(Application app, GameWindow window, Rect? area)
    {
        this.app = app;
        this.area = area;
        Adopt(window);
    }

    // MainWindow also rolls back when the replacement fails to open. Never
    // retain the initial recipient in the editor pipe or send to recovery UI.
    private GameWindow? Current => app.MainWindow is GameWindow window && windows.Contains(window) ? window : null;

    private void Adopt(GameWindow window)
    {
        windows.Add(window);
        window.AdoptReplacement = Adopt;
        window.Closed += Closed;
        app.MainWindow = window;
    }

    private async void Closed(object? sender, EventArgs args)
    {
        var window = (GameWindow)sender!;
        window.Closed -= Closed;
        window.AdoptReplacement = null;
        // The XAML handler publishes the cleanup task before this handler.
        // Old and new windows can finish in either order on the dispatcher.
        try { await window.WhenReleased; }
        catch (Exception) { /* GameWindow already reports cleanup failures. */ }
        windows.Remove(window);
        if (windows.Count == 0) released.TrySetResult();
    }

    public Task WhenReleased => released.Task;

    public Task ShowAsync(CancellationToken token)
    {
        var window = Current ?? throw new InvalidOperationException("No active player window.");
        if (!EngineLaunch.PluginsEnabled) window.Title += " · Без плагинов";
        return area is { } bounds ? window.ShowVmTestAsync(bounds, token) : window.ShowPreparedAsync(token);
    }

    public Task CloseAsync() => Current?.CloseForProjectDeletionAsync() ?? Task.CompletedTask;
    public void ReloadPerformanceSettings() => Current?.ReloadPerformanceSettings();
    public void ClearResourceCache() => Current?.ClearResourceCache();
}
