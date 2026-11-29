using System.Windows;
using System.Windows.Controls;

namespace KNE;

public sealed class SceneTestingWindow : GameWindow
{
    private readonly SceneTestingPlayback playback;
    internal SceneTestingChrome TestingChrome { get; }

    public SceneTestingWindow(ProjectInfo project, EditorSelection selection, bool sceneTest)
        : this(project, new SceneTestingPlayback(project, selection, sceneTest)) { }

    private SceneTestingWindow(ProjectInfo project, SceneTestingPlayback playback) : base(project, playback)
    {
        this.playback = playback;
        Title = (playback.IsSnapshot ? "Предпросмотр фрейма · " : "Тестировать сцену · ") + project.Title;
        Height = project.Engine.Window.Height + 70;
        ResizeMode = ResizeMode.CanResize;
        TestingChrome = new();
        var stageHost = (UIElement)Content;
        Content = null;
        TestingChrome.StageHost.Child = stageHost;
        Content = TestingChrome;
        TestingChrome.NextFrameButton.Visibility = playback.IsSnapshot ? Visibility.Collapsed : Visibility.Visible;
        TestingChrome.NextFrameButton.IsEnabled = false;
        TestingChrome.NextFrameButton.Click += async (_, _) => await ContinueDialogueAsync();
        TestingChrome.BackFrameButton.Click += async (_, _) => await BackInEditorAsync();
        TestingChrome.RestartSceneButton.Click += async (_, _) => await RestartEditorPlaybackAsync();
    }

    public Task InitializeAsync() => InitializeEditorPlaybackAsync();
    internal SceneTestSession? Scene => playback.Scene;
    internal EditorPreview? Frame => playback.Frame;

    private protected override void OnEditorFramePresented()
    {
        var story = playback.Story;
        string identity = story.Identity is { } frame
            ? $" · фрейм {frame.SceneFrameId} / в игре {frame.GlobalFrameId} · блок {frame.BlockId}" : "";
        if (Scene is { } scene)
        {
            TestingChrome.SceneEndOverlay.Visibility = scene.Completed ? Visibility.Visible : Visibility.Collapsed;
            TestingChrome.BackFrameButton.IsEnabled = scene.CanGoBack;
            TestingChrome.NextFrameButton.IsEnabled = !scene.Completed && CanContinueDialogue;
            TestingChrome.TestingStatus.Text = "Изолированный тест сцены · " + playback.Function + identity;
        }
        else if (Frame is { } snapshot)
        {
            TestingChrome.TestingStatus.Text = (snapshot.NeedsChoice || snapshot.NeedsInput) && !playback.SnapshotReady
                ? "Выберите ветку или введите ответ, чтобы построить снимок фрейма."
                : story.Completed ? "После выделенного сегмента нет текстового фрейма." : "Снимок фрейма · " + snapshot.Status + identity;
        }
    }
}

public partial class SceneTestingChrome : UserControl
{
    public SceneTestingChrome() => InitializeComponent();
}
