// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace KNE;

public partial class GameWindow
{
    /// <summary>The project presented by this game window.</summary>
    public ProjectInfo Project => project;
    private PluginHost? playerPlugins;
    private PlayerPluginBindings? playerBindings;
    private Task pluginCleanup = Task.CompletedTask;
    private readonly Grid pluginOverlay = new() { IsHitTestVisible = true };
    private readonly Dictionary<string, FrameworkElement> pluginViews = new(StringComparer.Ordinal);
    private void InitializePlayerPlugins(StartupTrace? trace = null)
    {
        Dispatcher.VerifyAccess();
        if (closed || playerPlugins != null || !EngineLaunch.PluginsEnabled || !project.Engine.Security.AllowPlugins) return;
        var host = new PluginHost(project.Path, false, this, project.PluginSandboxMode, project.DisabledApplicationPlugins, project.Engine.Security);
        try
        {
            host.LoadUi(default, project.ApplicationPlugins, deferOptIn: true, trace: trace);
            if (closed) { host.Dispose(); return; }
            playerPlugins = host;
            playerBindings = new(pluginOverlay, pluginViews, host.Api.screens, host.Api.Input,
                error => ShowStartupError(error, "Перехват ввода плагином"));
            GameStage.Children.Add(pluginOverlay); Panel.SetZIndex(pluginOverlay, 500);
            PreviewMouseDown += PluginMouseDown;
        }
        catch { if (playerPlugins == host) DisposePlayerPlugins(); else host.Dispose(); throw; }
    }
    private void PluginMouseDown(object sender, MouseButtonEventArgs e)
    {
        var position = e.GetPosition(GameStage);
        if (!new Rect(GameStage.RenderSize).Contains(position)) return;
        e.Handled = ProcessPluginInput(new("mouse", e.ChangedButton.ToString(), position.X, position.Y));
    }
    private bool ProcessPluginInput(PluginInput input) =>
        !startupFailed && playerPlugins?.Api.HasInputListeners == true &&
        playerBindings?.Input(input, runtime, ready) == true;

    private void RenderPluginScreens() => ApplyPluginScreens(runtime.PluginScreens, runtime.Variables);

    private void ApplyPluginScreens(IReadOnlyList<string> active, System.Text.Json.JsonElement variables)
    {
        if (playerBindings == null || startupFailed) { pluginOverlay.Visibility = Visibility.Collapsed; return; }
        playerBindings.Present(active, variables);
    }

    private void DisposePlayerPlugins()
    {
        Dispatcher.VerifyAccess();
        PreviewMouseDown -= PluginMouseDown;
        var host = playerPlugins;
        var bindings = playerBindings;
        playerPlugins = null;
        playerBindings = null;
        if (bindings != null)
        {
            var pending = bindings.Stop();
            pluginCleanup = pluginCleanup.IsCompletedSuccessfully ? pending : Task.WhenAll(pluginCleanup, pending);
            GameStage.Children.Remove(pluginOverlay);
        }
        host?.Dispose();
    }
}
