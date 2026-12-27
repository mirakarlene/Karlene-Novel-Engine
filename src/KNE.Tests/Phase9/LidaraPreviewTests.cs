// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using KNE.Tests.Phase8;
using KNE.Tests.Compatibility;
using System.IO;
using SDL;
using static SDL.SDL3;
using static SDL.SDL_EventType;
using Xunit;

namespace KNE.Tests.Phase9;

public sealed partial class LidaraPreviewTests
{
    private static unsafe SDL_WindowID Id(nint handle)
    {
        int count;
        var windows = SDL_GetWindows(&count);
        try
        {
            for (int i = 0; i < count; i++)
                if (SDL_GetPointerProperty(SDL_GetWindowProperties(windows[i]), SDL_PROP_WINDOW_WIN32_HWND_POINTER, 0) == handle)
                    return SDL_GetWindowID(windows[i]);
            throw new InvalidOperationException("No matching SDL window");
        }
        finally { SDL_free(windows); }
    }

    private static unsafe void Push(SDL_WindowID id, SDL_EventType type, SDL_Scancode key = default, int x = 0, int y = 0)
    {
        SDL_Event e = default;
        e.type = (uint)type;
        e.window.windowID = id;
        if (type == SDL_EVENT_KEY_DOWN) e.key.scancode = key;
        if (type is SDL_EVENT_MOUSE_BUTTON_DOWN or SDL_EVENT_MOUSE_BUTTON_UP)
        {
            e.button.button = 1;
            e.button.x = x;
            e.button.y = y;
        }
        // Literal UTF-8 data stays in the assembly until all mailboxes drain.
        fixed (byte* text = "Привет\0"u8)
        {
            if (type == SDL_EVENT_TEXT_INPUT) e.text.text = text;
            Assert.True(SDL_PushEvent(&e));
        }
    }

    [GpuTheory]
    [InlineData(OutputMode.Vulkan)]
    [InlineData(OutputMode.OpenGL)]
    public Task NativeOutputCoexistsWithEditorSdl2Layer(OutputMode mode) => LidaraPumpTests.OnVideoThread(() =>
    {
        // Keep the old editor's SDL2 class registered across two independent
        // SDL3 video lifetimes. Check that the old context remains usable.
        using var layer = new SilkLayerContext();
        for (int pass = 0; pass < 2; pass++)
        {
            using var display = new SceneDisplay();
            using var window = display.Open(mode, "native", 640, 480, default, hidden: true);
            window.Verify(default);
        }
        layer.Activate();
        return Task.CompletedTask;
    });

    [GpuTheory]
    [InlineData(OutputMode.Vulkan)]
    [InlineData(OutputMode.OpenGL)]
    public Task RoutingSurvivesRebindingAndClosingThePoller(OutputMode mode) => LidaraPumpTests.OnVideoThread(async () =>
    {
        using var display = new SceneDisplay();
        using var peer = new SceneDisplay();
        using var first = display.Open(mode, "first", 640, 480, default, hidden: true);
        using var second = peer.Open(mode, "second", 640, 480, default, hidden: true);
        var a = Id(first.NativeHandle);
        var b = Id(second.NativeHandle);
        List<WindowInput> one = [], two = [];
        using var left = first.Observe(() => { });
        using var old = second.Observe(() => { });
        while (left.Drain(one.Add)) { }
        Push(b, SDL_EVENT_TEXT_INPUT);
        while (left.Drain(one.Add)) { }
        Push(b, SDL_EVENT_KEY_DOWN, SDL_Scancode.SDL_SCANCODE_DELETE);
        old.Dispose();
        // One stale input is already in the old mailbox and the other is
        // still in SDL. Neither belongs to the new subscription on this id.
        await Task.Delay(5);
        var woke = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var right = second.Observe(() => woke.TrySetResult());
        Push(a, SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED);
        for (int i = 0; i < 145; ++i)
            Push(b, SDL_EVENT_KEY_DOWN, SDL_Scancode.SDL_SCANCODE_HOME);
        Push(b, SDL_EVENT_TEXT_INPUT);
        Push(a, SDL_EVENT_WINDOW_CLOSE_REQUESTED);
        while (left.Drain(one.Add)) { }
        while (right.Drain(two.Add)) { }
        Assert.Contains(one, i => i.Action == WindowAction.Resize);
        Assert.Contains(one, i => i.Action == WindowAction.Close);
        Assert.DoesNotContain(one, i => i.Action is WindowAction.Text or WindowAction.Key);
        Assert.DoesNotContain(two, i => i.Key == WindowKey.Delete || i.Action == WindowAction.Close);
        Assert.Equal(145, two.Count(i => i.Key == WindowKey.Home));
        Assert.Equal("Привет", Assert.Single(two, i => i.Action == WindowAction.Text).Text);
        Assert.True(woke.Task.IsCompleted);
        first.Dispose();
        display.Dispose();
        second.Verify(default);
        using var third = peer.Open(mode, "third", 640, 480, default, hidden: true);
        using var last = third.Observe(() => { });
        List<WindowInput> three = [];
        Push(b, SDL_EVENT_KEY_DOWN, SDL_Scancode.SDL_SCANCODE_END);
        Push(default, SDL_EVENT_QUIT);
        while (right.Drain(two.Add)) { }
        while (last.Drain(three.Add)) { }
        Assert.Contains(two, i => i.Key == WindowKey.End);
        Assert.Single(two, i => i.Action == WindowAction.Close);
        Assert.Single(three, i => i.Action == WindowAction.Close);
        Assert.DoesNotContain(three, i => i.Action == WindowAction.Key);
    });

    [GpuTheory]
    [InlineData(OutputMode.Vulkan, OutputMode.Vulkan)]
    [InlineData(OutputMode.OpenGL, OutputMode.OpenGL)]
    [InlineData(OutputMode.Vulkan, OutputMode.OpenGL)]
    public Task TwoDraftsAndCancelledThird(OutputMode api, OutputMode other) => LidaraPumpTests.OnVideoThread(async () =>
    {
        using var fixture = new TempProject();
        const string input = """
            function main()
              text_input([[{"variable":"answer","prompt":"Имя","auto_focus":true}]])
              d(nil,state.answer)
            end
            """;
        var path = fixture.Write("game/scenes/main.krl", input);
        var project = await fixture.LoadAsync();
        var selection = new EditorSelection(path, input, 3, null, false, "main", false);
        using var copy = new CompatibilityProject("D");
        var graphProject = await copy.LoadAsync();
        var graph = VisualScript.Parse(File.ReadAllText(graphProject.MainScenePath).Replace("Строка 101", "Черновик 101"));
        var branch = new EditorSelection(graphProject.MainScenePath, graph.Compile(editorPreview: false),
            1, "line101", false, graph.FunctionName, false);

        var displays = new PreviewDisplays();
        List<LidaraPreviewReceiver> outputs = [];
        List<Exception> errors = [];
        List<SessionCommand> edits = [], choices = [];
        var factory = new EditorPreviewFactory
        {
            TryCreateReceiver = (p, test) =>
            {
                var receiver = new LidaraPreviewReceiver(displays, p, test ? other : api, p.Title) { Failed = errors.Add };
                outputs.Add(receiver);
                return receiver;
            }
        };
        IPreviewReceiver Unexpected() => throw new InvalidOperationException("Unexpected fallback");
        await using var text = factory.CreateRun(project, selection, false, Unexpected);
        await using var scene = factory.CreateRun(graphProject, branch, true, Unexpected);
        var first = outputs[0];
        var second = outputs[1];
        first.Command = edits.Add;
        second.Command = choices.Add;
        await Task.WhenAll(text.StartAsync(default), scene.StartAsync(default));
        await text.PublishAsync(default);
        await scene.PublishAsync(default);
        Assert.True(text.AwaitingAnswer);
        Assert.Equal(2, second.State!.Answers.Length);
        Assert.NotSame(first.Dialogue.AutomationRoot, second.Dialogue.AutomationRoot);
        Assert.Equal(api, first.Window.Api);
        Assert.Equal(other, second.Window.Api);
        Assert.NotNull(first.Window.Presented);
        Assert.NotNull(second.Window.Presented);
        first.Window.Show();
        second.Window.Show();
        await Task.Delay(150);
        var before = scene.Current;
        var a = Id(first.Window.NativeHandle);
        var b = Id(second.Window.NativeHandle);
        var start = second.Window.Presented!.Id;

        // Close only the pending third session. SDL is already live but the
        // worker has not produced a frame that could outlive its owner.
        await using (var pending = factory.CreateRun(project, selection, false, Unexpected))
        {
            Assert.Equal(3, displays.Count);
            using var cancel = new CancellationTokenSource();
            var opening = pending.StartAsync(cancel.Token);
            Assert.False(opening.IsCompleted);
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
            Assert.Null(pending.Current);
        }
        Assert.Equal(2, displays.Count);
        Push(a, SDL_EVENT_WINDOW_FOCUS_GAINED);
        Assert.Equal(0, first.Dialogue.Selection?.Caret);
        Push(a, SDL_EVENT_TEXT_INPUT);
        second.Window.Resize(640, 480);
        await Until(() => first.Dialogue.Selection?.Caret >= 6 &&
            second.Window.Presented!.Id != start && second.Window.View.Width * second.Window.View.DpiX == 640);
        Assert.Equal(6, first.Dialogue.Selection?.Caret);
        Assert.Same(before, scene.Current);
        Assert.Same(before!.Snapshot, second.State!.Snapshot);
        Assert.Empty(choices);
        var submitted = first.Window.Presented!.Id;
        first.Window.Resize(960, 540);
        await Until(() => first.Window.Presented!.Id != submitted);
        Assert.Equal(6, first.Dialogue.Selection?.Caret);
        Push(a, SDL_EVENT_WINDOW_FOCUS_GAINED);
        Push(a, SDL_EVENT_KEY_DOWN, SDL_Scancode.SDL_SCANCODE_RETURN);
        await Until(() => edits.Count == 1);
        var submit = Assert.IsType<SessionCommand.Submit>(edits[0]);
        Assert.Equal("Привет", submit.Text);
        await text.SubmitAsync(submit.Text, submit.Cancel, default);
        await text.PublishAsync(default);
        Assert.Equal("Привет", text.Current!.Snapshot.Story.Text);
        Assert.False(text.Current.AllowChoices);
        await text.DisposeAsync();
        Assert.Equal(1, displays.Count);

        // Hit-test the actual logical caption through the resized projection.
        var drawing = second.Window.Presented!;
        var label = Assert.Single(drawing.Plan.Commands,
            c => c.Paint is KNE.Graphics.Abstractions.Text { Value: "Середина" }).Bounds;
        var projection = drawing.Projection;
        int x = (int)(projection.Left + projection.ScaleX * (label.X + label.Width / 2));
        int y = (int)(projection.Top + projection.ScaleY * (label.Y + label.Height / 2));
        Push(b, SDL_EVENT_MOUSE_BUTTON_DOWN, x: x, y: y);
        Push(b, SDL_EVENT_WINDOW_FOCUS_LOST);
        Push(b, SDL_EVENT_MOUSE_BUTTON_UP, x: x, y: y);
        await Task.Delay(80);
        Assert.Empty(choices);
        Push(b, SDL_EVENT_WINDOW_FOCUS_GAINED);
        Push(b, SDL_EVENT_MOUSE_BUTTON_DOWN, x: x, y: y);
        Push(b, SDL_EVENT_MOUSE_BUTTON_UP, x: x, y: y);
        await Until(() => choices.Count != 0);
        var choice = Assert.IsType<SessionCommand.Choose>(Assert.Single(choices));
        Assert.Equal(2, choice.Option);
        await scene.ChooseAsync(choice.Option, default);
        await scene.PublishAsync(default);
        Assert.Equal("Черновик 101", second.State!.Snapshot.Story.Text);
        Assert.True(scene.Scene!.CanGoBack);
        scene.ResetPresentation();
        await scene.Scene.BackAsync();
        await scene.PublishAsync(default);
        Assert.Equal(2, second.State.Answers.Length);
        Assert.Empty(errors);
        await scene.DisposeAsync();
        Assert.Equal(0, displays.Count);
        Assert.False(VideoActive());

        async Task Until(Func<bool> ready)
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            while (!ready())
            {
                Assert.Empty(errors);
                Assert.False(limit.IsCancellationRequested,
                    $"selection={first.Dialogue.Selection} view={second.Window.View} pixels={second.Window.Metrics()} actions={edits.Count}/{choices.Count}");
                await Task.Delay(10);
            }
        }
    });

    private static unsafe bool VideoActive() => SDL_WasInit(SDL_InitFlags.SDL_INIT_VIDEO) != 0;
}
#endif
