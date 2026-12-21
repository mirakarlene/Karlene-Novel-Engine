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
    private readonly Grid pluginOverlay = new() { IsHitTestVisible = true };
    private readonly Dictionary<string, FrameworkElement> pluginViews = new(StringComparer.Ordinal);
    private void InitializePlayerPlugins(StartupTrace? trace = null)
    {
        if (!EngineLaunch.PluginsEnabled || !project.Engine.Security.AllowPlugins) return;
        var host = new PluginHost(project.Path, false, this, project.PluginSandboxMode, project.DisabledApplicationPlugins, project.Engine.Security);
        try
        {
            host.Load(() => new EditorPluginContext(host.Api), applicationPlugins: project.ApplicationPlugins, deferOptIn: true, trace: trace); playerPlugins = host;
            GameStage.Children.Add(pluginOverlay); Panel.SetZIndex(pluginOverlay, 500);
            PreviewMouseDown += PluginMouseDown;
        }
        catch { host.Dispose(); throw; }
    }
    private void PluginMouseDown(object sender, MouseButtonEventArgs e)
    {
        var position = e.GetPosition(GameStage);
        if (!new Rect(GameStage.RenderSize).Contains(position)) return;
        e.Handled = ProcessPluginInput(new("mouse", e.ChangedButton.ToString(), position.X, position.Y));
    }
    private bool ProcessPluginInput(PluginInput input)
    {
        if (playerPlugins?.Api.HasInputListeners != true || startupFailed) return false;
        try
        {
            bool handled = playerPlugins.Api.Input(input);
            if (ready) _ = NotifyPluginInputAsync(input);
            return handled;
        }
        catch (Exception error) { ShowStartupError(error, "Перехват ввода плагином"); return true; }
    }
    private async Task NotifyPluginInputAsync(PluginInput input)
    {
        try { await runtime.NotifyPluginInputAsync(input); }
        catch (Exception error) { if (!closed) ShowStartupError(error, "Событие ввода плагина"); }
    }
    private void RenderPluginScreens() => ApplyPluginScreens(runtime.PluginScreens, runtime.Variables);

    private void ApplyPluginScreens(IReadOnlyList<string> active, System.Text.Json.JsonElement variables)
    {
        if (playerPlugins == null || startupFailed) { pluginOverlay.Visibility = Visibility.Collapsed; return; }
        foreach (string id in pluginViews.Keys.Where(id => !active.Contains(id)).ToArray()) { pluginOverlay.Children.Remove(pluginViews[id]); pluginViews.Remove(id); }
        foreach (string id in active)
        {
            if (!pluginViews.TryGetValue(id, out var view))
            {
                var definition = playerPlugins.Api.screens.FirstOrDefault(s => s.Id == id); if (definition == null) continue;
                view = definition.Create(variables); pluginViews.Add(id, view); pluginOverlay.Children.Add(view);
            }
            if (view is IPluginScreenView live)
                PluginFailure.Invoke(id, "Обновление игрового экрана", () => { live.UpdateState(variables); return true; });
        }
        pluginOverlay.Visibility = pluginViews.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private void DisposePlayerPlugins()
    {
        PreviewMouseDown -= PluginMouseDown; pluginOverlay.Children.Clear(); pluginViews.Clear(); playerPlugins?.Dispose(); playerPlugins = null;
    }
}
