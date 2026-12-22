// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KNE.Tests.Compatibility;
using Xunit;
using static KNE.Tests.Compatibility.PlayerTests;

namespace KNE.Tests.Phase4;

public sealed class PresentationTests
{
    internal static IGameSession Session(GameWindow window) => Field<IGameSession>(window, "runtime");

    // The WPF panel can already be visible during the opening command or a
    // worker timer tick. A synthetic click then loses the race to option two.
    // Wait for the same idle gate as ExecuteAsync without stopping the clock.
    internal static Task WaitForManualChoice(GameWindow window) =>
        Until(() => window.ChoicePanel.Children.Count == 2 && window.ChoicePanel.IsVisible &&
            Field<bool>(window, "ready") && Field<CancellationTokenSource?>(window, "execution") == null &&
            !Field<bool>(window, "pumpingSceneTime"));

    private static void KeyPress(GameWindow window, ShellTrace trace, UIElement target, Key key, int turn)
    {
        // A routed event preserves OriginalSource without injecting keys into
        // another foreground window. Record logical focus separately.
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        var focus = FocusManager.GetFocusedElement(window);
        bool ready = Field<bool>(window, "ready");
        target.RaiseEvent(args);
        trace.Record("key", new { Key = key.ToString(), Modifiers = Keyboard.Modifiers.ToString(),
            Source = args.OriginalSource.GetType().Name, Focus = focus?.GetType().Name, ready, args.Handled,
            Console = window.DebugOverlay.IsVisible }, turn);
    }

    [Fact]
    public Task A_MenuAndKeyboard() => WorkspaceTabsTests.Sta(async () =>
    {
        using var copy = new CompatibilityProject("A");
        var window = CreateWindow(await copy.LoadAsync());
        var trace = new ShellTrace("A");
        try
        {
            window.Show();
            await Until(() => window.StartButton.IsVisible && window.StartButton.IsEnabled);
            trace.Record("menu", new { window.MenuOverlay.IsVisible, window.StartButton.IsEnabled });
            await Start(window);
            var session = Session(window);
            var snapshot = session.AsRuntimeSession().Snapshot;
            trace.Record("start", new { snapshot.Story.Text, Applied = window.DialogueText.Text,
                window.DialoguePanel.IsVisible, Audio = session.Visuals.AudioChannels.Count() }, 1);
            KeyPress(window, trace, window, Key.F3, 1);
            Assert.True(window.DebugOverlay.IsVisible);
            KeyPress(window, trace, window.CommandInput, Key.F3, 1);
            Assert.False(window.DebugOverlay.IsVisible);
            KeyPress(window, trace, window, Key.Space, 2);
            await Until(() => window.MenuOverlay.IsVisible && window.StartButton.IsEnabled);
            trace.Record("return", new { window.MenuOverlay.IsVisible, Dialogue = window.DialoguePanel.IsVisible,
                Audio = Field<HashSet<string>>(window, "activeAudioChannels").Count,
                Retained = snapshot.Story.Text }, 2);
            await Start(window);
            Assert.NotSame(session, Session(window));
            trace.Record("restart", new { window.DialogueText.Text }, 1, 2);
            Assert.Null(window.PresentationMismatch);
        }
        finally { await window.CloseForProjectDeletionAsync(); }
        trace.Verify();
    });

    [Fact]
    public Task B_ChoiceAndInput() => WorkspaceTabsTests.Sta(async () =>
    {
        using var copy = new CompatibilityProject("B");
        var window = CreateWindow(await copy.LoadAsync());
        var trace = new ShellTrace("B");
        try
        {
            window.Show();
            await WaitForManualChoice(window);
            var runtime = Session(window).AsRuntimeSession();
            var before = runtime.Snapshot.Story;
            var options = window.ChoicePanel.Children.Cast<Button>().ToArray();
            trace.Record("choice", new { before.Options, before.ChoicePlacement, before.ChoiceTextAlignment,
                Applied = options.Select(b => new { b.Tag, ((TextBlock)b.Content).Text,
                    Alignment = ((TextBlock)b.Content).TextAlignment.ToString(), b.IsEnabled }) }, 1);
            options[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => window.PlayerInput.Answer.IsVisible);
            trace.Record("choose", new { Index = (int)options[0].Tag, runtime.Snapshot.Story.Kind,
                Original = before.Options[0], window.PlayerInput.IsVisible }, 2);
            var input = window.PlayerInput;
            // Display queues autofocus at DispatcherPriority.Input. Visibility
            // alone can still leave focus on the previous answer or scroll viewer.
            await Until(() => ReferenceEquals(FocusManager.GetFocusedElement(window), input.Answer));
            KeyPress(window, trace, input.Answer, Key.Space, 2);
            input.Answer.Text = "Мира";
            input.SubmitButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => window.CanContinueDialogue);
            trace.Record("input", new { runtime.Snapshot.Story.Text, Applied = window.DialogueText.Text,
                input.IsVisible }, 3);
            BenchmarkReplay(window);
            Assert.Null(window.PresentationMismatch);
        }
        finally { await window.CloseForProjectDeletionAsync(); }
        trace.Verify();
    });

    private static void BenchmarkReplay(GameWindow window)
    {
        if (Environment.GetEnvironmentVariable("KNE_PHASE4_TIMINGS") is not { Length: > 0 } path) return;
        // Measure the same confirmed state. Exclude delegate creation, IO and
        // assertions from the timed interval. No worker request or GPU wait.
        var apply = typeof(GameWindow).GetMethod("RenderOutput", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<Action>(window);
        var source = Session(window).AsRuntimeSession();
        var rows = new List<string> { "sample\toperation\tmicroseconds\tallocated" };
        var expected = window.DialogueText.Text;
        for (int i = -10; i < 30; i++)
        {
            Sample(i, "snapshot", () => GC.KeepAlive(source.Snapshot));
            Sample(i, "apply", apply);
            Assert.Equal(expected, window.DialogueText.Text);
        }
        using var output = new StreamWriter(new FileStream(Path.Combine(path, "replay.tsv"), FileMode.CreateNew));
        foreach (var row in rows) output.WriteLine(row);

        void Sample(int index, string operation, Action action)
        {
            long startBytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            action();
            double us = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - startBytes;
            if (index >= 0) rows.Add(FormattableString.Invariant($"{index + 1}\t{operation}\t{us:F3}\t{bytes}"));
        }
    }

    [Fact]
    public Task B_ConfirmedTimer() => WorkspaceTabsTests.Sta(async () =>
    {
        using var copy = new CompatibilityProject("B");
        var project = await copy.LoadAsync();
        var trace = new ShellTrace("timer");
        var seed = await Phase3.SessionTests.Initial(project);
        await using var player = new ProcessGameSession(project, _ => { });
        var surface = new ScenePreview();
        var source = player.AsRuntimeSession();
        surface.UseStandaloneSurface();
        try
        {
            await player.RestoreAsync(seed);
            Display("restore", 1);
            var first = surface.ChoicePanel.Children[0];
            await player.TickAsync(1.75);
            Display("tick 1.75", 2);
            Assert.Same(first, surface.ChoicePanel.Children[0]);
            await player.TickAsync(.25);
            Display("tick 0.25", 3);
            Assert.Equal("input", player.Story.Kind);
        }
        finally { surface.Stop(); }
        trace.Verify();

        void Display(string action, int turn)
        {
            var frame = source.Snapshot.Story;
            surface.DisplayScene(project, player.WindowSettings, player.Visuals, player.Story, false, true);
            trace.Record(action, new { seed.Seed, frame.Kind, frame.Text, Remaining = frame.ChoiceTimer?.RemainingSeconds,
                Options = surface.ChoicePanel.Children.Count, Timer = surface.ChoiceTimer.Visibility.ToString(),
                Input = surface.PlayerInput.Visibility.ToString() }, turn);
        }
    });

    [Fact]
    public Task D_DraftSurfaces() => WorkspaceTabsTests.Sta(async () =>
    {
        using var copy = new CompatibilityProject("D");
        var project = await copy.LoadAsync();
        string original = File.ReadAllText(project.MainScenePath);
        // CapturePreviewWork supplies different Lua for seeking and normal scene tests.
        var graph = VisualScript.Parse(original.Replace("\"Строка 101\"", "\"Черновик 101\""));
        var selection = new EditorSelection(project.MainScenePath, graph.Compile(editorPreview: true),
            1, "line101", false, graph.FunctionName);
        var trace = new ShellTrace("D");
        await using var frame = new EditorPreview(project, _ => { });
        await using var scene = new SceneTestSession(project, selection with { Source = graph.Compile() });
        var surface = new ScenePreview();
        surface.UseStandaloneSurface();
        try
        {
            await frame.SeekAsync(selection);
            Display("frame", frame.Window, frame.Visuals, frame.Story, 1);
            await frame.ChooseAsync(2);
            Assert.True(frame.Reached);
            Display("frame", frame.Window, frame.Visuals, frame.Story, 2);
            await scene.RestartAsync();
            Display("scene", scene.Window, scene.Visuals, scene.Story, 1);
            await scene.ChooseAsync(2);
            Display("scene", scene.Window, scene.Visuals, scene.Story, 2);
            Assert.Equal("Черновик 101", scene.Story.Text);
        }
        finally { surface.Stop(); }
        Assert.Equal(original, File.ReadAllText(project.MainScenePath));
        trace.Verify();

        void Display(string mode, RuntimeWindowSettings settings, SceneVisuals visuals, StoryFrame story, int turn)
        {
            surface.DisplayScene(project, settings, visuals, story, false, true);
            surface.Measure(new Size(1280, 720));
            surface.Arrange(new Rect(0, 0, 1280, 720));
            trace.Record(mode, new { story.Kind, story.Text, Block = story.Identity?.BlockId, story.Options,
                settings.Width, settings.Height, Applied = surface.DialogueText.Text,
                Stage = new { surface.PreviewStage.Width, surface.PreviewStage.Height },
                Buttons = surface.ChoicePanel.Children.Cast<Button>().Select(b => new { b.Tag, ((TextBlock)b.Content).Text }) }, turn);
        }
    });
}
