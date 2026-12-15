// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

public partial class GameWindow
{
    private GameplayUiPresenter? gameplayUi;

    private void ApplyGameplayUi(SceneVisuals visuals)
    {
        gameplayUi ??= new(SceneArea, DialoguePanel, SpeakerText, DialogueText, ChoicePanel, ShaderUiLayer,
            new Dictionary<string, System.Windows.Controls.Button>
            {
                ["save"] = SaveButton, ["load"] = LoadButton,
                ["pause"] = PauseButton,
                ["rollback"] = RollbackButton, ["history"] = HistoryButton
            }, project.Path, assets);
        gameplayUi.Apply(visuals, runtime.Story);
    }
}
