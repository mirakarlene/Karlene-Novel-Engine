// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace KNE;

/// <summary>Window-local v1 overlay. The worker receives notifications only after local interception.</summary>
internal sealed class PlayerPluginBindings(Grid overlay, Dictionary<string, FrameworkElement> views,
    IReadOnlyList<PluginGameScreen> screens, Func<PluginInput, bool> intercept, Action<Exception> report)
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly TaskCompletionSource drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int pending;
    private bool stopped;

    internal void Present(IReadOnlyList<string> active, JsonElement variables)
    {
        overlay.Dispatcher.VerifyAccess();
        if (stopped) return;
        // Most turns only update state. Snapshot disappearing IDs only when
        // necessary, before removing WPF children can trigger callbacks.
        List<string>? stale = null;
        foreach (string id in views.Keys)
            if (!active.Contains(id)) (stale ??= []).Add(id);
        if (stale != null)
        {
            foreach (string id in stale)
                if (views.Remove(id, out var previous)) overlay.Children.Remove(previous);
            if (stopped) return;
        }
        foreach (string id in active)
        {
            if (!views.TryGetValue(id, out var view))
            {
                var definition = screens.FirstOrDefault(s => s.Id == id);
                if (definition == null) continue;
                view = definition.Create(variables);
                if (stopped) return;
                overlay.Children.Add(view);
                views.Add(id, view);
            }
            if (view is IPluginScreenView live)
                PluginFailure.Invoke(id, "Обновление игрового экрана", () => { live.UpdateState(variables); return true; });
            if (stopped) return;
        }
        overlay.Visibility = views.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    internal bool Input(PluginInput input, IGameSession session, bool ready)
    {
        overlay.Dispatcher.VerifyAccess();
        if (stopped) return false;
        try
        {
            bool handled = intercept(input);
            // Do not await IPC on the routed event path. Start in input order
            // against this session, even if the player later replaces it.
            if (ready && !stopped) _ = NotifyAsync(session, input);
            return handled;
        }
        catch (Exception error) { if (!stopped) report(error); return true; }
    }

    private async Task NotifyAsync(IGameSession session, PluginInput input)
    {
        pending++;
        try { await session.NotifyPluginInputAsync(input, lifetime.Token); }
        catch (Exception error) { if (!stopped) report(error); }
        finally
        {
            if (--pending == 0 && stopped) drained.TrySetResult();
        }
    }

    internal Task Stop()
    {
        overlay.Dispatcher.VerifyAccess();
        if (stopped) return drained.Task;
        stopped = true;
        overlay.Children.Clear();
        views.Clear();
        overlay.Visibility = Visibility.Collapsed;
        try { lifetime.Cancel(); }
        catch (AggregateException error) { EngineDiagnostics.Trace("Остановка ввода плагина", error.Message); }
        lifetime.Dispose();
        if (pending == 0) drained.TrySetResult();
        return drained.Task;
    }
}
