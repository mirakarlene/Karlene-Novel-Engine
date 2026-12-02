// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

public partial class GameWindow
{
    private async void PlayerInput_Submitted(object? sender, TextInputSubmission submission)
    {
        if (runtime.Story.Kind != "input" || execution != null || MenuOverlay.Visibility == System.Windows.Visibility.Visible) return;
        if (await DispatchTriggerAsync(new("button", Button: submission.Cancel ? "input_cancel" : "input_submit"))) return;
        await ExecuteAsync(() => runtime.SubmitInputAsync(submission.Text, submission.Cancel, execution!.Token), operation: "Ввод ответа игрока", playerAction: true);
        if (runtime.Story.Kind == "input") PlayerInput.FocusAnswer();
    }
}
