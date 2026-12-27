// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace KNE;

/// <summary>Scaled rendering of an editor worker, with coalesced selection changes and explicit branch choices.</summary>
public partial class ScenePreview : UserControl
{
    // XAML constructs the control before its owning window can supply the
    // preview factories. Resolve the adapter on first use, once per surface.
    private EditorPreviewFactory factories = new();
    private PreviewAdapter? view;
    private PreviewAdapter adapter => view ??= factories.CreateAdapter();
    internal PresentedState? Presentation => adapter.Current;
    private EditorPreview? preview;
    private ProjectInfo? project;
    private EditorSelection? pendingSelection;
    private CancellationTokenSource? operation;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly SceneAssetCache assets = new();
    private SceneShaderPresenter? shaders;
    private Task shaderShutdown = Task.CompletedTask;
    internal Task WaitForShaderShutdownAsync() => shaderShutdown;
    private void ReleaseShaders() { if (shaders is { } previous) { shaders = null; shaderShutdown = Task.WhenAll(shaderShutdown, previous.DisposeAsync().AsTask()); } }
    private void ConfigureShaders()
    {
        ReleaseShaders();
        if (project == null) return;
        var owner = project;
        shaders = new(owner, this, shader => shader.Target switch {
            "background" => ShaderBackgroundLayer, "sprite" => CharacterImage, "ui" => ShaderUiLayer,
            "screen" when string.Equals(owner.Engine.Screens.Screens.FirstOrDefault(screen => screen.Id == renderedOverlay)?.Name.Trim(), shader.Screen.Trim(), StringComparison.OrdinalIgnoreCase) => MainScriptScreenViewbox.Visibility == Visibility.Visible ? MainScriptScreenViewbox : ScriptScreenViewbox,
            "screen" => null, _ => SceneArea }, error => PreviewStatus.Text = "Шейдер: " + error.GetBaseException().Message,
            ShaderBackgroundLayer, SceneArea, () => PreviewRasterScale);
        _ = shaders.InitializeAsync();
    }
    private readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private int revision;
    private bool active;
    private bool resetChoices;
    private bool captureSelection;
    public Func<EditorSelection?>? SelectionProvider { get; set; }
    public event EventHandler<int>? SceneChoiceRequested;
    public event EventHandler<TextInputSubmission>? SceneInputRequested;
    internal void StopChoicePresentation() { choicePresentation?.Stop(); ChoiceTimer.Visibility = Visibility.Collapsed; }
    /// <summary>Resets presentation clocks before replaying or restarting a scene, without creating a worker.</summary>
    public void ResetPresentation()
    {
        PlayerInput.Reset();
        choicePresentation?.Reset();
        ResetGameplayUi();
        DialogueEffects.Reset();
        sceneEffects?.Stop();
        AnimatedBackdrop.Configure(project?.Engine.Theme ?? new(), false);
        renderedBackdropAnimate = null;
        adapter.Reset();
        renderedOverlay = null;
    }
    private bool standalone;
    private SceneEffectsPresenter? sceneEffects;
    private string? renderedOverlay;
    private string? renderedBackgroundPath;
    private string? renderedCharacterPath;
    private string? renderedWindowBackground;
    private string? resourceScene;
    private bool? renderedBackdropAnimate;
    private ChoicePresentation? choicePresentation;
    private ProjectInfo? assetProject;
    private GameViewport Viewport => WpfScenePresentation.Viewport(PreviewStage, ViewportContent.RenderSize);
    private double PreviewRasterScale => Viewport.RasterScale;

    internal void UseStandaloneSurface(EditorPreviewFactory? owner = null)
    {
        if (owner != null) factories = owner;
        standalone = true;
        PreviewToolbar.Visibility = PreviewStatus.Visibility = Visibility.Collapsed;
        PreviewBorder.BorderThickness = new(0);
    }

    private void ViewportContent_SizeChanged(object sender, SizeChangedEventArgs args) => UpdateViewportFill(args.NewSize);

    private void UpdateViewportFill(Size viewport)
    {
        adapter.Resize(WpfScenePresentation.Viewport(PreviewStage, viewport));
        if (!standalone) return;
        var stage = new Size(PreviewStage.Width, PreviewStage.Height);
        var margin = EnginePresentation.BackgroundFillMargin(viewport, stage);
        DefaultBackground.Margin = DefaultBackgroundImage.Margin = BackgroundImage.Margin = margin;
        if (viewport.Width > 0 && viewport.Height > 0)
            AnimatedBackdrop.SetViewportScale(Viewport.Scale);
    }

    internal Task PrepareImagesAsync(ProjectInfo value, SceneVisuals visuals, CancellationToken token)
    {
        ConfigureAssets(value);
        bool defaultImageNeeded = !ReferenceEquals(project, value) && value.Engine.Theme.BackgroundImage != null;
        var assetsToDecode = new[] {
            renderedBackgroundPath != visuals.Background ? visuals.Background : null,
            renderedCharacterPath != visuals.Character ? visuals.Character : null,
            defaultImageNeeded ? ResourcePaths.Resolve(value.Path, value.Engine.Theme.BackgroundImage!) : null
        }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (assetsToDecode.Length == 0) return Task.CompletedTask;
        return Task.Run(() =>
        {
            foreach (string path in assetsToDecode) _ = assets.Load(path, token);
        }, token);
    }

    private void ConfigureAssets(ProjectInfo value)
    {
        if (ReferenceEquals(assetProject, value)) return;
        assets.Clear();
        assets.Configure(value.Engine.Performance.Graphics);
        assetProject = value;
    }

    public void DisplayScene(ProjectInfo value, RuntimeWindowSettings window, SceneVisuals visuals, StoryFrame story, bool animate, bool allowChoices)
        => DisplayFrame(value, new(adapter.Capture(new(window, story, visuals, null, default, [], null, 0)), animate, allowChoices), story, visuals);

    internal void DisplayFrame(ProjectInfo value, PreviewFrame frame, StoryFrame story, SceneVisuals visuals)
    {
        bool allowChoices = frame.AllowChoices;
        UseStandaloneSurface();
        if (!ReferenceEquals(project, value)) { ConfigureAssets(value); project = value; ApplyTheme(); ConfigureShaders(); }
        RenderScene(frame.Snapshot, story, visuals, frame.Animate, allowChoices);
        ChoicePanel.IsHitTestVisible = allowChoices;
        ScriptScreenCanvas.IsHitTestVisible = MainScriptScreenCanvas.IsHitTestVisible = allowChoices && story.Triggers.Any(trigger => trigger.Kind is "button" or "hotspot");
        foreach (var entry in previewUiButtons)
            entry.Value.IsHitTestVisible = allowChoices && story.Triggers.Any(trigger => trigger.Matches(new("button", Button: entry.Key)) || trigger.Kind == "hotspot");
    }

    public ScenePreview()
    {
        InitializeComponent();
        PlayerInput.Answer.Padding = PlayerInput.Password.Padding = new Thickness(10, 4, 10, 4);
        PlayerInput.SubmitButton.Margin = new Thickness(0, 8, 8, 0);
        PlayerInput.CancelButton.Margin = new Thickness(0, 8, 0, 0);
        InlineTextPresentation.SetLinkHandler(this, uri =>
        {
            if (project?.Engine.Security.AllowNetwork != true) return Task.CompletedTask;
            try { using var browser = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
            catch (Exception error) { PreviewStatus.Text = error.GetBaseException().Message; }
            return Task.CompletedTask;
        });
        sceneEffects = new(VisualLayer, BackgroundImage, CharacterImage, SceneFlash, SceneTitle);
        debounce.Tick += async (_, _) =>
        {
            debounce.Stop();
            try
            {
                if (captureSelection)
                {
                    captureSelection = false;
                    pendingSelection = SelectionProvider?.Invoke();
                    if (pendingSelection == null) { Select(null); return; }
                }
                await RunAsync(reset: true);
            }
            catch (Exception error) { ClearScene(); PreviewStatus.Text = error.Message; }
        };
    }

    public void Open(ProjectInfo value)
    {
        Stop(); project = value; assets.Configure(value.Engine.Performance.Graphics); active = true; ConfigureShaders();
        preview = factories.CreateFrame(value);
        ApplyTheme();
    }

    public void Select(EditorSelection? selection)
    {
        if (!active) return;
        if (selection == null)
        {
            revision++; debounce.Stop(); operation?.Cancel();
            pendingSelection = null; captureSelection = false;
            ClearScene();
            return;
        }
        captureSelection = false; pendingSelection = selection; revision++;
        operation?.Cancel();
        debounce.Stop(); debounce.Start();
    }

    public void RequestSelection()
    {
        if (!active) return;
        captureSelection = true; revision++; operation?.Cancel();
        debounce.Stop(); debounce.Start();
    }

    public void Stop()
    {
        active = false; revision++; debounce.Stop(); operation?.Cancel();
        captureSelection = resetChoices = false;
        ResetPresentation();
        assets.Clear(); BackgroundImage.Source = CharacterImage.Source = DefaultBackgroundImage.Source = null;
        assetProject = null;
        renderedBackgroundPath = renderedCharacterPath = null;
        var previous = preview; preview = null; pendingSelection = null;
        AnimatedBackdrop.Configure(project?.Engine.Theme ?? new(), false);
        project = null;
        ReleaseShaders();
        resourceScene = null;
        if (previous != null) _ = DisposePreviousAsync(previous);
    }

    private async Task DisposePreviousAsync(EditorPreview previous)
    {
        await gate.WaitAsync();
        try { await previous.DisposeAsync(); }
        finally { gate.Release(); }
    }

    private async Task RunAsync(bool reset, int? choice = null, TextInputSubmission? input = null)
    {
        if (!active || preview == null || pendingSelection == null || (!reset && (captureSelection || debounce.IsEnabled))) return;
        var current = preview; var selected = pendingSelection with { FromMain = FromMainInput.IsChecked == true }; int version = revision;
        operation?.Cancel();
        var cancellation = new CancellationTokenSource(); operation = cancellation;
        bool entered = false;
        try
        {
            await gate.WaitAsync(cancellation.Token); entered = true;
            cancellation.Token.ThrowIfCancellationRequested();
            SetBusy(true); PreviewStatus.Text = "Подготовка кадра…";
            if (reset)
            {
                if (resetChoices) { current.ResetChoices(); resetChoices = false; }
                await current.SeekAsync(selected, cancellation.Token);
            }
            else if (choice != null) await current.ChooseAsync(choice.Value, cancellation.Token);
            else if (input != null) await current.SubmitInputAsync(input.Text, input.Cancel, cancellation.Token);
            else await current.StepAsync(cancellation.Token);
            // The worker can finish after cancellation, including a second request
            // for the same selection. Only the current operation may touch the surface.
            if (!cancellation.IsCancellationRequested && version == revision && active)
            {
                if (reset) adapter.Reset();
                RenderSnapshot(current, selected.Animate);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            if (!cancellation.IsCancellationRequested && version == revision && active)
            {
                ClearScene();
                var report = GameErrorReport.TryGet(error);
                PreviewStatus.Text = report == null ? error.Message : $"Ошибка {report.File}:{report.Line}: {report.Message}";
                PreviewStatus.ToolTip = report?.ToDisplayText();
            }
        }
        finally
        {
            if (entered) gate.Release();
            if (ReferenceEquals(operation, cancellation)) { operation = null; if (active) SetBusy(false); }
            cancellation.Dispose();
        }
    }

    private void Seek_Click(object sender, RoutedEventArgs e) => RequestSelection();
    private void FromMain_Changed(object sender, RoutedEventArgs e) => RequestSelection();
    private void Reset_Click(object sender, RoutedEventArgs e) { resetChoices = true; RequestSelection(); }
    private async void Step_Click(object sender, RoutedEventArgs e) => await RunAsync(reset: false);

    private void SetBusy(bool value)
    {
        StepButton.IsEnabled = !value && pendingSelection != null && !captureSelection && preview != null && !preview.NeedsChoice && preview.Story.CanAdvance;
        ChoicePanel.IsEnabled = !value;
        PlayerInput.IsEnabled = !value;
    }

    private void ApplyTheme()
    {
        if (project == null) return;
        var theme = project.Engine.Theme;
        var viewport = project.Engine.Window;
        SceneArea.Width = standalone ? 1280 : viewport.Width;
        SceneArea.Height = standalone ? 720 : viewport.Height;
        Resources["GameTextBrush"] = Brush(theme.TextColor);
        Resources["GameAccentBrush"] = Brush(theme.AccentColor);
        SceneArea.Background = EnginePresentation.CreateBackground(theme);
        renderedWindowBackground = null;
        DefaultBackground.Background = EnginePresentation.CreateBackground(theme);
        DefaultBackgroundImage.Source = LoadImage(theme.BackgroundImage == null ? null : ResourcePaths.Resolve(project.Path, theme.BackgroundImage));
        EnginePresentation.ApplyDialogueTheme(theme, new(PreviewStage.Width, PreviewStage.Height), DialoguePanel, SpeakerText, DialogueText);
        SpeakerText.FontFamily = DialogueText.FontFamily = new FontFamily(theme.FontFamily);
        PreviewStage.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty, DialogueText.FontFamily);
        SceneTitle.FontFamily = new FontFamily(theme.FontFamily); SceneTitle.Foreground = Brush(theme.TextColor);
        CharacterImage.Width = theme.CharacterWidth;
        ClearScene();
    }

    private void ClearScene()
    {
        ResetGameplayUi();
        DialogueEffects.Reset();
        choicePresentation?.Reset();
        sceneEffects?.Stop();
        ScriptScreenCanvas.Children.Clear(); ScriptScreenViewbox.Visibility = Visibility.Collapsed;
        MainScriptScreenCanvas.Children.Clear(); MainScriptScreenViewbox.Visibility = Visibility.Collapsed;
        renderedOverlay = null;
        BackgroundImage.Source = CharacterImage.Source = null;
        renderedBackgroundPath = renderedCharacterPath = null;
        renderedBackdropAnimate = null;
        adapter.Reset();
        PlayerInput.Reset();
        choicePresentation?.Reset();
        DialoguePanel.Visibility = Visibility.Collapsed; ChoicePanel.Children.Clear();
        AnimatedBackdrop.Configure(project?.Engine.Theme ?? new(), false);
        StepButton.IsEnabled = false;
    }

    private void RenderSnapshot(EditorPreview value, bool animate)
    {
        var view = value.ReadView();
        RenderScene(adapter.Capture(view), view.Story, view.Visuals, animate);
        PreviewStatus.Text = value.Status; PreviewStatus.ToolTip = null;
        StepButton.IsEnabled = !value.NeedsChoice && value.Story.CanAdvance;
    }

    private void RenderScene(RuntimeSnapshot snapshot, StoryFrame story, SceneVisuals visuals, bool animate, bool allowChoices = true)
    {
        if (project == null) return;
        var (state, changes) = adapter.Project(snapshot, Viewport);
        var window = state.Snapshot.Window;
        var frame = state.Snapshot.Story;
        var theme = project.Engine.Theme;
        string? scenePath = visuals.Scene?.File ?? story.Identity?.Scene.Split("::", StringSplitOptions.None)[0];
        shaders?.SetScene(scenePath, visuals.Scene?.Function);
        if (shaders != null) _ = shaders.SetActiveAsync(visuals.ShaderSuppressions.Length == 0 ? visuals.Shaders : []);
        shaders?.SetFrame(window, visuals, story);
        if (scenePath != resourceScene)
        {
            if (resourceScene != null && project.Engine.Performance.UnloadPreviousScene) assets.RetainForScene(project, visuals);
            resourceScene = scenePath;
        }
        var performance = project.Engine.ScenePerformance.For(scenePath, visuals.Scene?.Function);
        animate &= performance.EffectsQuality != "low";
        AnimatedBackdrop.SetQuality(performance.EffectsQuality);
        if (!standalone) { SceneArea.Width = window.Width; SceneArea.Height = window.Height; }
        if (renderedWindowBackground != window.Background)
        {
            renderedWindowBackground = window.Background;
            SceneArea.Background = Brush(window.Background);
            if (standalone) PreviewBorder.Background = SceneArea.Background;
        }
        DefaultBackground.Visibility = !visuals.BackgroundsCleared && window.Background == theme.BackgroundColor ? Visibility.Visible : Visibility.Collapsed;
        DefaultBackgroundImage.Visibility = DefaultBackground.Visibility;
        if (renderedBackgroundPath != visuals.Background) { BackgroundImage.Source = LoadImage(visuals.Background); renderedBackgroundPath = visuals.Background; }
        if (standalone)
        {
            ViewportBackdrop.Background = DefaultBackground.Background;
            ViewportBackdrop.Visibility = DefaultBackground.Visibility;
            ViewportBackground.Source = BackgroundImage.Source ??
                (DefaultBackground.Visibility == Visibility.Visible ? DefaultBackgroundImage.Source : null);
            ViewportBackground.Visibility = ViewportBackground.Source != null ? Visibility.Visible : Visibility.Collapsed;
            UpdateViewportFill(ViewportContent.RenderSize);
        }
        if (renderedCharacterPath != visuals.Character) { CharacterImage.Source = LoadImage(visuals.Character); renderedCharacterPath = visuals.Character; }
        bool defaultAnimations = !project.Engine.Performance.DisableDefaultAnimations;
        AnimatedBackdrop.Visibility = defaultAnimations && visuals.Background == null && theme.BackgroundImage == null && DefaultBackground.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        bool animateBackdrop = animate && defaultAnimations;
        if (renderedBackdropAnimate != animateBackdrop) { AnimatedBackdrop.Configure(theme, animateBackdrop); renderedBackdropAnimate = animateBackdrop; }
        CharacterImage.HorizontalAlignment = visuals.Position switch { "left" => HorizontalAlignment.Left, "right" => HorizontalAlignment.Right, _ => HorizontalAlignment.Center };
        sceneEffects!.Apply(visuals, animate, performance.PostProcessing);
        if (changes.Screen)
        {
            ScriptScreenCanvas.Children.Clear();
            MainScriptScreenCanvas.Children.Clear();
            var layout = project.Engine.Screens.Screens.FirstOrDefault(item => item.Id == visuals.OverlayScreen);
            ScriptScreenViewbox.Visibility = layout != null && visuals.ScreenLayer == "overlay" ? Visibility.Visible : Visibility.Collapsed;
            MainScriptScreenViewbox.Visibility = layout != null && visuals.ScreenLayer == "main" ? Visibility.Visible : Visibility.Collapsed;
            ScriptScreenViewbox.Opacity = MainScriptScreenViewbox.Opacity = visuals.ScreenOpacity;
            var targetCanvas = visuals.ScreenLayer == "main" ? MainScriptScreenCanvas : ScriptScreenCanvas;
            if (layout != null)
                foreach (var element in layout.Elements)
                {
                    var view = ScreenRenderer.Create(element, theme, project.Path, text => visuals.ScreenTexts.GetValueOrDefault(text) ?? text.Replace("{{title}}", project.Title)
                        .Replace("{{subtitle}}", project.Engine.Game.Subtitle).Replace("{{start_label}}", project.Engine.Game.StartLabel)
                        .Replace("{{continue_label}}", project.Engine.Game.ContinueLabel).Replace("{{exit_label}}", project.Engine.Game.ExitLabel), path => assets.Load(path));
                    view.Width = element.Width; view.Height = element.Height; Canvas.SetLeft(view, element.X); Canvas.SetTop(view, element.Y);
                    GameTriggerInput.SetButtonId(view, "screen:" + layout.Name + "/" + element.Id);
                    targetCanvas.Children.Add(view); ScreenRenderer.Animate(view, element, animate);
                }
            renderedOverlay = visuals.OverlayScreen;
        }
        PlayerInput.DisplaySnapshot(frame, allowChoices);
        choicePresentation ??= new(ChoicePanel, ChoiceTimer, button =>
        {
            button.FontSize = 16;
            button.Foreground = Brush(theme.TextColor); button.Background = Brush(theme.ButtonColor); button.BorderBrush = Brush(theme.AccentColor);
        }, async (sender, args) =>
        {
            if (sender is not Button { Tag: int option }) return;
            if (standalone) SceneChoiceRequested?.Invoke(this, option);
            else await RunAsync(reset: false, choice: option);
            args.Handled = true;
        });
        choicePresentation.Display(story, animate && theme.AnimationEnabled, Brush(theme.AccentColor), state);
        if (changes.Dialogue)
        {
            DialoguePanel.Visibility = frame.Text.Length > 0 || frame.Options.Length > 0 || state.ShowInput
                ? Visibility.Visible : Visibility.Collapsed;
            WpfScenePresentation.SetDialogue(SpeakerText, DialogueText, frame.Speaker, frame.Text);
        }
        ApplyGameplayUi(visuals, story);
        RenderNarrative(story, visuals, animate);
    }

    private static Brush Brush(string color) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
    private BitmapImage? LoadImage(string? path)
    {
        if (path == null) return null;
        return assets.Load(path);
    }
}
