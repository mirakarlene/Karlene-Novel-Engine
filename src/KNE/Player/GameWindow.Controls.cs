// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace KNE;

public partial class GameWindow
{
    private const int ReadLinesLimit = 30000;
    private bool dialogueHidden;
    private bool skipReadLines;
    private bool automaticDialogue;
    private bool continueKeyHeld;
    private StoryFrame? automaticFrame;
    private long automaticSince;
    private double automaticDelay;

    private bool CanUseStoryControls => ready && !closed && !startupFailed && !systemFrozen && !historyOpen &&
        confirmation == null && videoPlayback == null && execution == null && !pumpingSceneTime && !returningToMenu &&
        MenuOverlay.Visibility != Visibility.Visible && !preMenuActive;

    private void InitializeStoryControls()
    {
        PreviewMouseWheel += StoryControls_MouseWheel;
        PreviewMouseUp += (_, args) =>
        {
            if (args.ChangedButton != MouseButton.Middle || !CanUseStoryControls ||
                GameTriggerInput.UsesOwnInput(args.OriginalSource as DependencyObject) || SceneTakesMiddleButton()) return;
            args.Handled = ToggleDialogueVisibility();
        };
        Deactivated += (_, _) => continueKeyHeld = false;
        PreviewKeyUp += (_, args) =>
        {
            if (args.Key is Key.LeftCtrl or Key.RightCtrl) continueKeyHeld = false;
        };
    }

    private async void StoryControls_MouseWheel(object sender, MouseWheelEventArgs args)
    {
        if (!CanUseStoryControls || args.Delta == 0 || GameTriggerInput.IsEditing(args.OriginalSource as DependencyObject) ||
            DebugOverlay.IsMouseOver || CanScroll(args.OriginalSource as DependencyObject, args.Delta) ||
            TriggerScope()?.Triggers.Any(trigger => trigger.Matches(new("wheel", Button: args.Delta > 0 ? "up" : "down"))) == true) return;
        args.Handled = true;
        if (args.Delta > 0) await RollbackAsync();
        else await RollForwardAsync();
    }

    private static bool CanScroll(DependencyObject? target, int delta)
    {
        while (target is Visual or System.Windows.Media.Media3D.Visual3D)
        {
            if (target is ScrollViewer scroll && (delta > 0 ? scroll.VerticalOffset > 0 : scroll.VerticalOffset < scroll.ScrollableHeight)) return true;
            target = VisualTreeHelper.GetParent(target);
        }
        return false;
    }

    private bool SceneTakesMiddleButton() => TriggerScope()?.Triggers.Any(trigger =>
        trigger.EffectiveMouseButton == "middle" && trigger.Kind is "double_click" or "long_press" or "gesture") == true;

    private async Task<bool> HandleStoryControlKeyAsync(KeyEventArgs args)
    {
        var key = args.Key == Key.System ? args.SystemKey : args.Key;
        var modifiers = Keyboard.Modifiers;
        var source = args.OriginalSource as DependencyObject;
        if (!GameTriggerInput.IsEditing(source) &&
            (key == Key.F && modifiers == ModifierKeys.None || key == Key.Enter && modifiers == ModifierKeys.Alt))
        {
            args.Handled = true;
            if (!args.IsRepeat) ToggleFullscreen();
            return true;
        }
        if (!CanUseStoryControls || GameTriggerInput.UsesOwnInput(source) ||
            runtime.Story.Kind == "input") return false;
        if (key is Key.LeftCtrl or Key.RightCtrl && modifiers == ModifierKeys.Control)
        {
            continueKeyHeld = true;
            return false; // The modifier still participates in game and console shortcuts.
        }
        if (modifiers != ModifierKeys.None) return false;
        switch (key)
        {
            case Key.PageUp: args.Handled = true; await RollbackAsync(); return true;
            case Key.PageDown: args.Handled = true; await RollForwardAsync(); return true;
            case Key.H: args.Handled = true; if (!args.IsRepeat) ToggleDialogueVisibility(); return true;
            case Key.Tab:
                args.Handled = true;
                if (!args.IsRepeat)
                {
                    skipReadLines = !skipReadLines;
                    if (skipReadLines) SetAutomaticDialogue(false);
                }
                return true;
            default: return false;
        }
    }

    private bool ToggleDialogueVisibility()
    {
        if (!dialogueHidden && runtime.Story.Kind != "dialogue") return false;
        SetDialogueHidden(!dialogueHidden);
        return true;
    }

    private void SetDialogueHidden(bool hidden)
    {
        dialogueHidden = hidden;
        DialoguePanel.Opacity = hidden ? 0 : 1;
        DialoguePanel.IsHitTestVisible = !hidden;
        if (!hidden && DialoguePanel.IsVisible) DialoguePanel.Focus();
    }

    private void AutoDialogueButton_Click(object sender, RoutedEventArgs args)
    {
        if (!CanUseStoryControls) return;
        skipReadLines = false;
        SetAutomaticDialogue(!automaticDialogue);
    }

    private void SetAutomaticDialogue(bool enabled)
    {
        automaticDialogue = enabled;
        automaticFrame = null;
        RefreshAutomaticDialogueLabel();
    }

    private void RefreshAutomaticDialogueLabel()
    {
        AutoDialogueButton.Content = ResolveScreenText(automaticDialogue ? GameTextCatalog.AutoDialogueOnLabel : GameTextCatalog.AutoDialogueLabel);
        System.Windows.Automation.AutomationProperties.SetItemStatus(AutoDialogueButton,
            automaticDialogue ? GameTextCatalog.AutoDialogueOnLabel : GameTextCatalog.AutoDialogueLabel);
    }

    private async Task RunAutomaticDialogueAsync()
    {
        var frame = runtime.Story;
        if (!CanUseStoryControls || dialogueHidden || CommandInput.IsKeyboardFocusWithin || !frame.CanAdvance || frame.WaitForKey || frame.Kind != "dialogue")
        {
            automaticFrame = null;
            if (frame.Kind is "choice" or "input" or "completed") skipReadLines = false;
            return;
        }
        if (skipReadLines || continueKeyHeld && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (preferences.ReadLines.Contains(DialogueKey(frame)))
            {
                await ContinueDialogueAsync();
                return;
            }
            skipReadLines = false;
        }
        if (!automaticDialogue || frame.RemainingSeconds.HasValue) { automaticFrame = null; return; }
        if (automaticFrame == null || !SameNarrativeStop(automaticFrame, frame))
        {
            automaticFrame = frame;
            automaticSince = Stopwatch.GetTimestamp();
            automaticDelay = Math.Clamp(.8 + InlineText.Parse(frame.Text).Text.Length * .025, .8, 5);
        }
        if (Stopwatch.GetElapsedTime(automaticSince).TotalSeconds >= automaticDelay) await ContinueDialogueAsync();
    }

    private void RememberReadDialogue(StoryFrame frame)
    {
        if (preview || frame.Kind != "dialogue" || frame.Reveal != null || frame.VisiblePrefix != null || frame.VisibleSuffix != null) return;
        if (preferences.ReadLines.Count >= ReadLinesLimit || !preferences.ReadLines.Add(DialogueKey(frame))) return;
        preferencesDirty = true;
    }

    private static string DialogueKey(StoryFrame frame)
    {
        string source = frame.Identity is { } identity ? $"{identity.Scene}\n{identity.GlobalFrameId}\n{identity.BlockId}" :
            $"{frame.Speaker}\n{frame.Text}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)).AsSpan(0, 8));
    }

    private void ResetStoryControls()
    {
        SetDialogueHidden(false);
        skipReadLines = continueKeyHeld = false;
        SetAutomaticDialogue(false);
        rollForward.Clear();
    }
}
