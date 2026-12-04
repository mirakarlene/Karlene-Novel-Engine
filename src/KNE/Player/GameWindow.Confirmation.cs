// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace KNE;

public partial class GameWindow
{
    private TaskCompletionSource<bool>? confirmation;

    // The full-trust plugin API is synchronous. Keep the game's confirmation surface responsive.
    internal bool ConfirmPluginPermission(string title, string message)
    {
        var answer = preparingBeforeOpen
            ? ConfirmSystemRequestAsync(title, message, blockFlowLifetime.Token)
            : ConfirmInGameAsync(title, message, blockFlowLifetime.Token);
        if (!answer.IsCompleted)
        {
            var frame = new DispatcherFrame();
            answer.GetAwaiter().OnCompleted(() => frame.Continue = false);
            Dispatcher.PushFrame(frame);
        }
        return answer.IsCompletedSuccessfully && answer.Result;
    }

    private async Task<bool> ConfirmInGameAsync(string title, string message, CancellationToken token = default)
    {
        if (closed || confirmation != null) return false;
        var previousFocus = Keyboard.FocusedElement;
        var response = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        confirmation = response;
        ConfirmationTitle.Text = title;
        ConfirmationMessage.Text = message;
        ConfirmationOverlay.Visibility = Visibility.Visible;
        UpdatePlayClock();
        ConfirmationNo.Focus();
        try { return await response.Task.WaitAsync(token); }
        finally
        {
            confirmation = null;
            ConfirmationOverlay.Visibility = Visibility.Collapsed;
            UpdatePlayClock();
            lastSceneTick = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!closed && previousFocus is UIElement { IsVisible: true, IsEnabled: true } element) element.Focus();
        }
    }

    private void Confirmation_Click(object sender, RoutedEventArgs e) => CompleteConfirmation(ReferenceEquals(sender, ConfirmationYes));

    private void CompleteConfirmation(bool accepted) => confirmation?.TrySetResult(accepted);
}
