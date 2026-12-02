// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace KNE;

public partial class GameWindow
{
    private readonly GameTriggerInput triggerInput = new();
    private readonly TriggerSignalQueue pendingTriggerSignals = new();
    private WindowTriggerInput advancedTriggers = null!;
    private bool dispatchingTriggers;
    private bool triggerDrainScheduled;
    private long SceneVisit => runtime.Visuals.Scene?.Visit ?? 0;
    private bool HasButtonTrigger(string id) => ready && runtime.Story.Triggers.Any(trigger => trigger.Matches(new("button", Button: id)));

    private void InitializeTriggerInput()
    {
        PreviewMouseDown += (_, args) =>
        {
            if (args.ChangedButton == MouseButton.Right && TryTogglePauseMenu()) args.Handled = true;
        };
        advancedTriggers = new(this, SceneArea, TriggerScope, QueueTrigger);
        PreviewKeyUp += (_, args) => triggerInput.KeyUp(args);
        Deactivated += (_, _) => triggerInput.Reset();
        SceneArea.PreviewMouseLeftButtonUp += async (_, args) =>
        {
            if (!ready || startupFailed || execution != null) return;
            var signal = GameTriggerInput.PointerSignal(runtime.Story, GameTriggerInput.FindButton(args.OriginalSource as DependencyObject), project.Engine.Screens, args.GetPosition(SceneArea), SceneArea.RenderSize);
            if (!runtime.Story.Triggers.Any(trigger => trigger.Matches(signal))) return;
            args.Handled = true;
            if (!advancedTriggers.DeferSingleClick(args, signal)) await DispatchTriggerAsync(signal);
        };
        DialoguePanel.IsVisibleChanged += (_, args) =>
        {
            if (ready && !historyOpen && !startupFailed && !closed && args.OldValue is true && args.NewValue is false)
            {
                QueueTrigger(SceneVisit, new("text_closed"));
            }
        };
    }
    private bool TryTogglePauseMenu()
    {
        if (!ready || closed || startupFailed || preMenuActive || execution != null || historyOpen ||
            systemFrozen || confirmation != null || videoPlayback != null || DebugOverlay.IsMouseOver) return false;
        if (MenuOverlay.Visibility == Visibility.Visible)
        {
            ShowGameplay();
            return true;
        }
        if (project.Engine.Screens.Find("pause") == null) return false;
        if (project.Engine.Game.RightMousePriority == "scene_triggers" &&
            TriggerScope()?.Triggers.Any(trigger => trigger.EffectiveMouseButton == "right" &&
                trigger.Kind is "double_click" or "long_press" or "gesture") == true) return false;
        ShowMenu();
        return true;
    }
    private WindowTriggerScope? TriggerScope()
    {
        if (!ready || closed || startupFailed || systemFrozen || historyOpen || confirmation != null || videoPlayback != null || MenuOverlay.Visibility == Visibility.Visible)
            return null;
        var story = runtime.Story;
        return !story.Completed && story.Triggers.Count != 0 ? new(SceneVisit, story.Triggers) : null;
    }

    private void QueueTrigger(long visit, TriggerSignal signal)
    {
        pendingTriggerSignals.Enqueue(visit, signal);
        ScheduleTriggerDrain();
    }

    private void ScheduleTriggerDrain()
    {
        if (closed || dispatchingTriggers || triggerDrainScheduled || execution != null || !pendingTriggerSignals.HasItems) return;
        triggerDrainScheduled = true;
        _ = Dispatcher.BeginInvoke(new Action(async () =>
        {
            triggerDrainScheduled = false;
            await DrainTriggerSignalsAsync();
        }));
    }

    private void ResetTriggerInput()
    {
        triggerInput.Reset();
        advancedTriggers.Reset();
        pendingTriggerSignals.Clear();
    }

    private async Task DrainTriggerSignalsAsync()
    {
        if (closed || startupFailed || dispatchingTriggers || execution != null) return;
        dispatchingTriggers = true;
        try
        {
            while (!closed && execution == null && pendingTriggerSignals.TryTake(SceneVisit, out var signal))
                if (signal.Kind == "text_closed" || TriggerScope() != null) await DispatchTriggerAsync(signal);
        }
        finally { dispatchingTriggers = false; }
    }
    private async Task<bool> DispatchTriggerAsync(TriggerSignal signal)
    {
        if (!ready || closed || startupFailed || execution != null || !runtime.Story.Triggers.Any(trigger => trigger.Matches(signal))) return false;
        await ExecuteAsync(async () =>
        {
            var previous = runtime.Story;
            await runtime.TriggerAsync(signal, execution!.Token);
            if (SameNarrativeStop(previous, runtime.Story)) return;
            rollForward.Clear();
            if (runtime.Story.Kind != "dialogue" && dialogueHidden) SetDialogueHidden(false);
        }, operation: "Событие триггера");
        return true;
    }
    private Task<bool> TryButtonTriggerAsync(object sender)
    {
        string? id = GameTriggerInput.ButtonId(sender as Button, project.Engine.Screens);
        return id == null ? Task.FromResult(false) : DispatchTriggerAsync(new("button", Button: id));
    }
}
