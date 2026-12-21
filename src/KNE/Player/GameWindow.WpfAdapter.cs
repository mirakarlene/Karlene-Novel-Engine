// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Windows;
using System.Windows.Media;

namespace KNE;

public partial class GameWindow
{
    private readonly WpfPlayerAdapter playerView = new();
    private void RenderOutput() => playerView.Present(this, clock: false);

    private GameViewport Viewport(Size size)
    {
        var dpi = VisualTreeHelper.GetDpi(GameStage);
        return new(size.Width, size.Height, dpi.DpiScaleX, dpi.DpiScaleY, GameStage.Width, GameStage.Height);
    }

    // One receiver per window. It borrows the active session and its host-specific
    // drawing resources. GameSessionOwner remains the sole owner of its lifetime.
    private sealed class WpfPlayerAdapter
    {
        private readonly RuntimePresenter presenter = new();
        private SessionSnapshotReader reader = new();
        private IGameSession? source;
        private long generation, version;
        private RuntimeSnapshot? painted;
        private SessionView last;
        private string? mode = Environment.GetEnvironmentVariable("KNE_PLAYER_PRESENTATION");

        internal void Present(GameWindow window, bool clock)
        {
            window.Dispatcher.VerifyAccess();
            if (window.closed || window.startupFailed || window.systemFrozen) return;
            if ((window.execution != null || window.pumpingSceneTime) && !window.presentDuringOperation)
            {
                // In-flight variable notifications are for the console, not a confirmed scene.
                window.RenderConsole();
                return;
            }

            var session = window.runtime;
            if (!ReferenceEquals(source, session))
            {
                generation = presenter.BeginSession();
                source = session;
                version = 0;
                painted = null;
                last = default;
                reader = new();
            }

            var view = SessionView.Read(session);
            var area = window.Viewport(window.SceneViewport.RenderSize);
            var environment = new PresentationArea(window.preferences.Language ?? "", area.Width, area.Height, area.RasterScale);
            var current = presenter.Current;
            bool legacy = mode == "legacy";
            RuntimeSnapshot? snapshot = legacy ? null : reader.Publish(view);
            bool changed = legacy
                ? !ReferenceEquals(last.Story, view.Story) || !ReferenceEquals(last.Visuals, view.Visuals) || last.Window != view.Window
                : !ReferenceEquals(current?.Snapshot, snapshot);
            if (clock && !changed && !window.refreshScreenResources && !window.scenePolicyChanged)
            {
                // A Viewbox resize or DPI change is handled by WPF. Refresh the area
                // without calling plugin factories, changing window bounds or replaying media.
                if (current != null && !legacy && current.Area != environment)
                    presenter.Apply(generation, version, snapshot!, environment);
                window.RefreshPlayerStatus();
                return;
            }

            using var timing = RuntimeProfile.Measure("wpf.scene.apply");
            PresentedState? state = null;
            PlayerChanges changes;
            if (legacy)
                changes = window.LegacyChanges(view);
            else
            {
                if (changed) version++;
                var update = presenter.Apply(generation, version, snapshot!, environment);
                if (update == null) return;
                state = update.Value.State;
                changes = PlayerChanges.Calculate(state, window.renderedSettings,
                    window.renderedStory == null ? null : painted?.Story,
                    window.renderedVisuals == null ? null : painted?.Visuals,
                    window.preview, window.restoreSceneImages, window.refreshScreenResources);

                // Compare pure decisions before touching any WPF control. Fall back for
                // this window on the first mismatch. Never submit two sets of effects.
                if (mode == "compare")
                {
                    var previous = window.LegacyChanges(view);
                    if (previous != changes || !Matches(view, state))
                    {
                        window.PresentationMismatch = $"Generation {generation}, version {version}: {previous} / {changes}";
                        window.QueueOutput(window.PresentationMismatch);
                        mode = "legacy";
                        changes = previous;
                        state = null;
                    }
                }
            }

            if (!ReferenceEquals(session, window.runtime)) return;
            last = view;
            if (window.ApplyPresentation(view, state, changes)) painted = state?.Snapshot;
        }

        private static bool Matches(in SessionView view, PresentedState state)
        {
            var story = view.Story;
            var frame = state.Snapshot.Story;
            if (view.Window != state.Snapshot.Window || story.Kind != frame.Kind || story.Text != frame.Text ||
                story.Speaker != frame.Speaker || story.Input != frame.Input || story.InputFeedback != frame.InputFeedback ||
                story.ChoiceTimer != frame.ChoiceTimer || story.ChoicePlacement != frame.ChoicePlacement ||
                story.ChoiceTextAlignment != frame.ChoiceTextAlignment || !state.Snapshot.PluginScreens.SequenceEqual(view.Screens))
                return false;
            if (story.Kind != "choice") return state.Answers.IsEmpty;
            if (story.Options.Count != state.Answers.Length) return false;
            for (int i = 0; i < state.Answers.Length; i++)
            {
                var old = story.ChoiceOptions is { } options && i < options.Count
                    ? options[i] : new ChoiceOptionState(story.Options[i], true);
                if (state.Answers[i].Index != i + 1 || state.Answers[i].Option != old) return false;
            }
            return true;
        }
    }

    internal string? PresentationMismatch { get; private set; }

    private PlayerChanges LegacyChanges(in SessionView view)
    {
        var story = view.Story;
        var scene = view.Visuals;
        if (!preview && story.EndAction == "menu") return new() { Menu = true };
        return new(false, view.Window != renderedSettings,
            renderedStory == null || story.Kind != renderedStory.Kind || story.Speaker != renderedStory.Speaker ||
                story.Text != renderedStory.Text || !story.Options.SequenceEqual(renderedStory.Options),
            restoreSceneImages || scene.Background != renderedVisuals?.Background,
            restoreSceneImages || scene.Character != renderedVisuals?.Character,
            refreshScreenResources || scene.ScreenVersion != renderedVisuals?.ScreenVersion || scene.OverlayScreen != renderedVisuals?.OverlayScreen,
            !scene.AudioChannels.Any(c => c.Channel == "music") && scene.MusicVersion != renderedVisuals?.MusicVersion,
            !scene.AudioChannels.Any(c => c.Channel == "sfx") && scene.Sound != null && scene.SoundVersion != renderedVisuals?.SoundVersion);
    }

    private bool ApplyPresentation(in SessionView view, PresentedState? state, PlayerChanges changes)
    {
        try { ApplyPluginScreens(view.Screens, view.Variables); }
        catch (Exception error) { ShowStartupError(error, "Экран плагина"); return false; }
        RefreshPlayerStatus(refreshDiagnostics: false);
        if (scenePresentationSuspended || returningToMenu)
        {
            UpdatePerformanceOverlay(null, null, 0);
            UpdateScreenButtons();
            return false;
        }
        // A terminal action must win before SetActiveAsync, opening media or
        // applying a completed line. The menu owns teardown and session replacement.
        if (changes.Menu)
        {
            HandleSceneEnd(view.Story);
            return false;
        }
        if (changes.Window) ApplyStoryWindow(state?.Snapshot.Window ?? view.Window);
        ApplyPerformance(view.Visuals, view.Location, view.LogicMilliseconds);
        RenderStory(view, state, changes.Dialogue);
        RenderVisuals(view.Visuals, view.Window, changes);
        ApplyGameplayUi(view.Visuals);
        RenderNarrative(view.Story, view.Visuals);
        RenderScriptHud(view.Visuals);
        shaders?.SetFrame(view.Window, view.Visuals, view.Story);
        HandleSceneEnd(view.Story);
        return true;
    }

    private void ApplyStoryWindow(RuntimeWindowSettings settings)
    {
        Title = translations.Translate(GameTextCategory.MainMenu, settings.Title);
        // Presentation resets must not reapply the same story dimensions to a resized window.
        if (appliedStoryWindowSize != (settings.Width, settings.Height))
        {
            if (renderedSettings == null && vmInitialArea is { } area && WindowState == WindowState.Normal && !fullscreen)
                ApplyVmBounds(area, settings.Width, settings.Height);
            else
            {
                if (settings.Width != appliedStoryWindowSize.Width) Width = settings.Width;
                if (settings.Height != appliedStoryWindowSize.Height) Height = settings.Height;
            }
            appliedStoryWindowSize = (settings.Width, settings.Height);
        }
        Background = Brush(settings.Background);
        bool defaultBackground = settings.Background == project.Engine.Theme.BackgroundColor;
        DefaultBackground.Background = defaultBackground ? EnginePresentation.CreateBackground(project.Engine.Theme) : Background;
        DefaultBackgroundImage.Visibility = defaultBackground ? Visibility.Visible : Visibility.Collapsed;
        UpdateDefaultBackdropVisibility(defaultBackground);
        renderedSettings = settings;
    }
}
