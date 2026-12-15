// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Controls;

namespace KNE;

public partial class ScenePreview
{
    private GameplayUiPresenter? gameplayUi;
    private readonly Dictionary<string, Button> previewUiButtons = [];

    private void ApplyGameplayUi(SceneVisuals visuals, StoryFrame story)
    {
        if (project is null) return;
        gameplayUi ??= new(SceneArea, DialoguePanel, SpeakerText, DialogueText, ChoicePanel, ShaderUiLayer, previewUiButtons, project.Path, assets);
        foreach (string target in GameplayUiStyle.ButtonTargets.Where(target => target is not ("choice" or "auto_save")))
        {
            bool configured = visuals.UiConfigurations.Any(entry => entry.Target == target);
            if (configured && !previewUiButtons.ContainsKey(target))
            {
                var button = new Button
                {
                    Content = target switch { "save" => "Сохранить", "load" => "Загрузить", "rollback" => "Назад", "history" => "История", _ => "Меню" },
                    IsHitTestVisible = false, Focusable = false, Tag = target
                };
                button.BorderBrush = Brush(project.Engine.Theme.AccentColor);
                previewUiButtons.Add(target, button);
                SceneArea.Children.Add(button);
            }
            if (previewUiButtons.TryGetValue(target, out var existing))
                existing.Visibility = configured ? Visibility.Visible : Visibility.Collapsed;
        }
        gameplayUi.Apply(visuals, story);
    }

    private void ResetGameplayUi()
    {
        gameplayUi?.Reset(); gameplayUi = null;
        foreach (var button in previewUiButtons.Values) SceneArea.Children.Remove(button);
        previewUiButtons.Clear();
    }
}
