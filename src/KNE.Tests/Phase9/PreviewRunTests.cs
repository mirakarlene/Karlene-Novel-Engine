// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using KNE.Tests.Compatibility;
using Xunit;

namespace KNE.Tests.Phase9;

public sealed class PreviewRunTests
{
    private sealed class Receiver : IPreviewReceiver
    {
        internal readonly List<PreviewFrame> Frames = [];
        internal Func<Task>? Prepare;
        internal int Resets, Completions, Disposals;
        public Task PrepareAsync(PreviewFrame frame, CancellationToken token) => Prepare?.Invoke() ?? Task.CompletedTask;
        public void Present(PreviewFrame frame) => Frames.Add(frame);
        public void Reset() => Resets++;
        public void Complete() => Completions++;
        public ValueTask DisposeAsync() { Disposals++; return default; }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RecoveryKeepsDraftBranchAndHistory(bool sceneTest)
    {
        using var copy = new CompatibilityProject("D");
        var project = await copy.LoadAsync();
        var original = File.ReadAllText(project.MainScenePath);
        var graph = VisualScript.Parse(original.Replace("\"Строка 101\"", "\"Черновик 101\""));
        var selection = new EditorSelection(project.MainScenePath, graph.Compile(editorPreview: !sceneTest),
            1, "line101", false, graph.FunctionName);
        var first = new Receiver();
        var second = new Receiver();
        int scenes = 0, frames = 0;
        var factory = new EditorPreviewFactory
        {
            TryCreateReceiver = (_, _) => first,
            CreateScene = (p, s) => { scenes++; return new(p, s); },
            CreateFrame = p => { frames++; return new(p, _ => { }); }
        };
        await using (var run = factory.CreateRun(project, selection, sceneTest, () => throw new InvalidOperationException()))
        {
            Assert.Equal(0, scenes + frames);
            var opening = run.StartAsync(default);
            Assert.Same(opening, run.StartAsync(default));
            await opening;
            await run.PublishAsync(default);
            var choice = Assert.Single(first.Frames);
            Assert.True(choice.AllowChoices);
            Assert.Equal(sceneTest, choice.Animate);
            Assert.Equal(sceneTest, run.Scene != null);
            Assert.Equal(!sceneTest, run.Frame != null);
            var scene = run.Scene;
            var frame = run.Frame;

            await run.ChooseAsync(2, default);
            await run.PublishAsync(default);
            var confirmed = first.Frames[1];
            Assert.Equal("Черновик 101", confirmed.Snapshot.Story.Text);
            Assert.Equal("line101", confirmed.Snapshot.Story.Identity?.BlockId);
            Assert.Equal(sceneTest, confirmed.AllowChoices);

            var failed = new Receiver { Prepare = () => Task.FromException(new IOException("surface")) };
            await Assert.ThrowsAsync<IOException>(() => run.ReplaceReceiverAsync(failed, default));
            Assert.Empty(failed.Frames);
            Assert.Equal(1, failed.Disposals);
            Assert.Equal(0, first.Disposals);
            Assert.Same(confirmed, run.Current);
            await run.ReplaceReceiverAsync(second, default);
            Assert.Same(confirmed, Assert.Single(second.Frames));
            Assert.Same(scene, run.Scene);
            Assert.Same(frame, run.Frame);
            Assert.Equal(1, first.Disposals);
            Assert.Equal(1, scenes + frames);
            if (scene != null)
            {
                Assert.True(scene.CanGoBack);
                run.ResetPresentation();
                Assert.Null(run.Current);
                await scene.BackAsync();
                await run.PublishAsync(default);
                Assert.Equal(1, second.Resets);
                Assert.Equal(choice.Snapshot.Story.Kind, second.Frames[1].Snapshot.Story.Kind);
                Assert.False(scene.CanGoBack);
            }
        }
        Assert.Equal(1, second.Disposals);
        Assert.Equal(original, File.ReadAllText(project.MainScenePath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnsupportedReceiverFallsBackBeforeOpening(bool throws)
    {
        using var fixture = new TempProject();
        var project = await fixture.LoadAsync();
        var selection = new EditorSelection(project.MainScenePath, "", 1, null, false, "main");
        var fallback = new Receiver();
        int attempts = 0;
        var factory = new EditorPreviewFactory
        {
            TryCreateReceiver = (_, _) => throws ? throw new NotSupportedException() : null,
            CreateFrame = _ => throw new InvalidOperationException()
        };
        await using (var run = factory.CreateRun(project, selection, false, () => { attempts++; return fallback; }))
        {
            Assert.Equal(1, attempts);
            Assert.Null(run.Frame);
        }
        Assert.Equal(1, fallback.Disposals);
        var broken = new EditorPreviewFactory { TryCreateReceiver = (_, _) => throw new IOException() };
        Assert.Throws<IOException>(() => broken.CreateRun(project, selection, false, () => fallback));
    }

    [Fact]
    public Task FinishedSceneTransfersItsLastVisibleWpfFrameWithoutRestart() => WorkspaceTabsTests.Sta(async () =>
    {
        using var fixture = new TempProject();
        const string source = "function main()\n d(nil,'Last')\nend";
        string path = fixture.Write("game/scenes/main.krl", source);
        var project = await fixture.LoadAsync();
        var window = new SceneTestingWindow(project, new(path, source, 2, null, false, "main", false), true);
        var receiver = new Receiver();
        try
        {
            await window.InitializeAsync();
            var last = Assert.IsType<PreviewFrame>(window.Run.Current);
            Assert.Same(last.Snapshot, window.SceneSurface.Presentation!.Snapshot);
            var scene = Assert.IsType<SceneTestSession>(window.Run.Scene);
            await scene.AdvanceAsync();
            await window.Run.PublishAsync(default);
            Assert.True(scene.Completed);
            Assert.True(await window.TryReplaceReceiverAsync(() => receiver));
            Assert.Null(window.SceneSurface.Presentation);
            Assert.Same(last, Assert.Single(receiver.Frames));
            Assert.Equal(1, receiver.Completions);
            Assert.True(scene.Completed && scene.CanGoBack);
        }
        finally { await window.CloseForProjectDeletionAsync(); }
        Assert.Equal(1, receiver.Disposals);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CloseDrainsPreparationAndRejectsLateFrame(bool recovering) => WorkspaceTabsTests.Sta(async () =>
    {
        using var fixture = new TempProject();
        const string source = "function main()\n d(nil,'First')\nend";
        string path = fixture.Write("game/scenes/main.krl", source);
        var project = await fixture.LoadAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Model a decoder that cannot cancel its last step. The host still
        // has to reject the result and wait before disposing its resources.
        var waiting = new Receiver { Prepare = () => { entered.SetResult(); return release.Task; } };
        var first = recovering ? new Receiver() : waiting;
        var window = new SceneTestingWindow(project, new(path, source, 2, null, false, "main", false),
            true, new() { TryCreateReceiver = (_, _) => first });
        try
        {
            var opening = window.InitializeAsync();
            Task<bool>? handoff = null;
            if (recovering)
            {
                await opening;
                Assert.Equal("First", Assert.Single(first.Frames).Snapshot.Story.Text);
                handoff = window.TryReplaceReceiverAsync(() => waiting);
            }
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.False(await window.TryReplaceReceiverAsync(() => throw new InvalidOperationException()));
            var closing = window.CloseForProjectDeletionAsync();
            Assert.False(closing.IsCompleted);
            Assert.Equal(0, first.Disposals);
            release.SetResult();
            await closing;
            await opening;
            if (handoff != null) Assert.False(await handoff);
            Assert.Empty(waiting.Frames);
            Assert.Null(window.Run.Current);
            Assert.Equal(1, waiting.Disposals);
            Assert.Equal(1, first.Disposals);
        }
        finally
        {
            release.TrySetResult();
            await window.CloseForProjectDeletionAsync();
        }
    });
}
