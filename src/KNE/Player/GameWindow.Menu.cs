// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace KNE;

public partial class GameWindow
{
    private bool scenePresentationSuspended;
    private bool restoreSceneImages;
    private bool returningToMenu;

    private void SuspendScenePresentation()
    {
        scenePresentationSuspended = true;
        performanceScene = performanceFunction = null;
        preparedImageScene = null;
        BackgroundImage.Source = CharacterImage.Source = DefaultBackgroundImage.Source = null;
        sceneEffects?.Stop();
        SceneTitle.Visibility = Visibility.Collapsed;
        gameplayUi?.Reset();
        refreshScreenResources = true;
        ScriptScreenViewbox.Visibility = MainScriptScreenViewbox.Visibility = Visibility.Collapsed;
        ScriptScreenCanvas.Children.Clear();
        MainScriptScreenCanvas.Children.Clear();
        if (shaders != null) _ = shaders.SetActiveAsync([]);
        if (preparedSession == null) assets.Clear();
        DefaultBackground.Background = EnginePresentation.CreateBackground(project.Engine.Theme);
        DefaultBackground.Visibility = Visibility.Visible;
        UpdateDefaultBackdropVisibility(true);
    }

    private bool ResumeScenePresentation()
    {
        if (!scenePresentationSuspended) return false;
        scenePresentationSuspended = false;
        restoreSceneImages = true;
        return true;
    }

    private BitmapSource? CaptureMenuTransition(MenuTransitionSettings transition) =>
        transition.IsEnabled && !preview && preferences.Animate && project.Engine.Theme.AnimationEnabled &&
        IsVisible && WindowState != WindowState.Minimized ? SceneTransitionPresenter.Capture(GameStage, SceneRasterScale) : null;

    private async Task ReturnToMainMenuAsync(bool restartWithoutMenu = false, bool immediate = false)
    {
        if (closed || returningToMenu) return;
        returningToMenu = true;
        try
        {
            var transition = project.Engine.Game.MainMenuReturnTransition;
            var previous = immediate ? null : CaptureMenuTransition(transition);
            var root = GameStage;
            using var cover = previous == null ? null : SceneTransitionPresenter.Hold(root, previous);
            ready = false;
            CloseAudio();
            if (immediate)
            {
                // Render the menu in this dispatch before waiting for a fresh VM.
                StopDialogueReveal();
                MenuOverlay.IsEnabled = false;
                if (project.Engine.Screens.Find("main_menu") == null) SuspendScenePresentation();
                ShowMenu();
            }
            else SuspendScenePresentation();
            await runtime.DisposeAsync();
            if (closed) return;
            runtime = CreateGameSession();
            ResetPlayTime();
            await PrepareNextGameAsync(blockFlowLifetime.Token);
            rollback.Clear();
            ResetStoryControls();
            autosave.Reset();
            sceneSaves.Reset();
            ResetTriggerInput();
            DialogueEffects.Reset();
            StopDialogueReveal();
            choicePresentation?.Reset();
            renderedStory = null;
            renderedVisuals = null;
            if (project.Engine.Screens.Find("main_menu") == null && restartWithoutMenu)
            {
                cover?.Dispose();
                returningToMenu = false;
                await StartGameAsync();
            }
            else
            {
                if (!immediate) ShowMenu();
                cover?.Dispose();
                if (previous != null)
                    await SceneTransitionPresenter.PlayMenuAsync(root, previous, transition, blockFlowLifetime.Token, SceneRasterScale);
            }
        }
        catch (OperationCanceledException) when (closed) { }
        catch (Exception error) { if (!closed) ShowStartupError(error, "Возврат в главное меню"); }
        finally
        {
            if (immediate && !closed && !startupFailed) MenuOverlay.IsEnabled = true;
            returningToMenu = false;
            RunMainMenuEvent();
        }
    }
}
