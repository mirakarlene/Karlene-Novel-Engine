namespace KNE;

public partial class GameWindow
{
    private GameplayUiPresenter? gameplayUi;

    private void ApplyGameplayUi(SceneVisuals visuals)
    {
        gameplayUi ??= new(SceneArea, DialoguePanel, SpeakerText, DialogueText, ChoicePanel,
            new Dictionary<string, System.Windows.Controls.Button>
            {
                ["save"] = SaveButton, ["load"] = LoadButton,
                ["pause"] = PauseButton,
                ["rollback"] = RollbackButton, ["history"] = HistoryButton
            }, project.Path, assets);
        gameplayUi.Apply(visuals);
    }
}
