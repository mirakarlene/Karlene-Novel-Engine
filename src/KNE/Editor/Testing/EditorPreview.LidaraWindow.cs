// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_HOST
using System.Diagnostics;
using System.Windows.Threading;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Sdl;
using KNE.Player.UI;

namespace KNE;

// Test composition explicitly admits each draft and route. No global setting,
// game argument or WPF window is needed to open the native preview.
internal sealed class LidaraPreviewWindows(OutputMode mode, Func<ProjectInfo, EditorSelection, bool, bool> admits)
{
    internal PreviewDisplays Displays { get; } = new();
    internal EditorPreviewFactory Factory() => new() { Standalone = Create };

    private IStandalonePreview? Create(ProjectInfo project, EditorSelection selection, bool sceneTest)
    {
        if (!admits(project, selection, sceneTest)) return null;
        try { return new LidaraPreviewWindow(Displays, project, selection, sceneTest, mode); }
        catch (Exception ex) when (mode == OutputMode.Auto && ex is OutputUnavailable or OutputFault or SdlFailure)
        {
            // A rejected probe never starts Lua. Explicit APIs report their
            // own failures and remain distinguishable in the experiment.
            EngineDiagnostics.Trace("Lidara.UI", "preview fallback: " + ex.Message);
            return null;
        }
    }
}

internal sealed class LidaraPreviewWindow : IStandalonePreview
{
    private readonly ProjectInfo project;
    private readonly EditorSelection selection;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? opening;
    private bool closed, busy, shown, error;
    private long tick;

    internal PreviewRun Run { get; }
    internal LidaraPreviewReceiver Receiver { get; }
    public string ProjectPath => project.Path;
    public event Action? Closed;

    internal LidaraPreviewWindow(PreviewDisplays displays, ProjectInfo project, EditorSelection selection,
        bool sceneTest, OutputMode mode)
    {
        this.project = project;
        this.selection = selection;
        var area = System.Windows.SystemParameters.WorkArea;
        string title = (sceneTest ? "Тестировать сцену · " : "Предпросмотр фрейма · ") + project.Title;
        Receiver = new(displays, project, mode, title, new(area.Left, area.Top, area.Width, area.Height));
        Run = new EditorPreviewFactory().CreateRun(project, selection, sceneTest, () => Receiver);
        Receiver.Panel!.Invoke = Control;
        Receiver.Command = Command;
        Receiver.Busy = () => busy || closed;
        Receiver.CloseRequested = () => _ = CloseAsync();
        Receiver.Failed = Fail;
        Receiver.WindowChanged = window => { if (shown) window.Show(); };
        timer.Tick += Tick;
    }

    public Task OpenAsync() => opening ??= ExecuteAsync(() => Run.StartAsync(lifetime.Token));

    private void Control(string button)
    {
        if (closed || busy) return;
        if (button == "close") { _ = CloseAsync(); return; }
        if (Run.Scene is not { } scene) return;
        if (button == "next")
        {
            var signal = new TriggerSignal("button", Button: "next");
            if (scene.Story.Triggers.Any(t => t.Matches(signal)))
                _ = ExecuteAsync(() => scene.TriggerAsync(signal, lifetime.Token));
            else if (scene.Story.CanAdvance && !scene.Story.WaitForKey)
                _ = ExecuteAsync(() => scene.AdvanceAsync(lifetime.Token));
        }
        else if (button == "restart" || button == "back" && scene.CanGoBack)
            _ = ExecuteAsync(() =>
            {
                Run.ResetPresentation();
                return button == "back" ? scene.BackAsync(lifetime.Token) : scene.RestartAsync(lifetime.Token);
            });
    }

    private void Command(SessionCommand command)
    {
        if (busy || closed || error) return;
        var ct = lifetime.Token;
        switch (command)
        {
            case SessionCommand.Choose choice:
                _ = ExecuteAsync(() => Run.ChooseAsync(choice.Option, ct));
                break;
            case SessionCommand.Submit submit:
                _ = ExecuteAsync(() => Run.SubmitAsync(submit.Text, submit.Cancel, ct));
                break;
            case SessionCommand.Advance when Run.Scene is { Story.CanAdvance: true } scene:
                _ = ExecuteAsync(() => scene.AdvanceAsync(ct));
                break;
        }
    }

    private void Tick(object? sender, EventArgs args)
    {
        if (Receiver.HasModal) { tick = Stopwatch.GetTimestamp(); return; }
        if (busy || closed || error || Run.Scene is not { Story.NeedsTick: true } scene) return;
        double seconds = Math.Clamp(Stopwatch.GetElapsedTime(tick).TotalSeconds, .001, 60);
        _ = ExecuteAsync(() => scene.TickAsync(seconds, lifetime.Token));
    }

    private async Task ExecuteAsync(Func<Task> action)
    {
        if (busy || closed || error) return;
        busy = true;
        timer.Stop();
        try
        {
            await action();
            if (closed) return;
            var scene = Run.Scene;
            var story = scene?.Story ?? Run.Frame!.Story;
            string detail = story.Identity is { } id
                ? $" · фрейм {id.SceneFrameId} / в игре {id.GlobalFrameId} · блок {id.BlockId}" : "";
            string status = scene != null ? "Изолированный тест сцены · " + (selection.Function ?? "сценарий") + detail :
                Run.AwaitingAnswer ? "Выберите ветку или введите ответ, чтобы построить снимок фрейма." :
                story.Completed ? "После выделенного сегмента нет текстового фрейма." : "Снимок фрейма · " + Run.Frame!.Status + detail;
            bool next = !story.WaitForKey && (story.CanAdvance ||
                story.Triggers.Any(t => t.Matches(new("button", Button: "next"))));
            Receiver.SetStatus(status, scene != null, next, scene?.CanGoBack == true, scene?.Completed == true);
            // An empty scene has no prior frame under its end controls.
            if (scene?.Completed == true && Run.Current == null) await BlankAsync();
            await Run.PublishAsync(lifetime.Token);
            if (closed) return;
            Reveal();
            tick = Stopwatch.GetTimestamp();
            if (scene is { Completed: false, Story.NeedsTick: true }) timer.Start();
        }
        catch (OperationCanceledException) when (closed) { }
        catch (Exception ex)
        {
            if (closed) return;
            error = true;
            try
            {
                Run.ResetPresentation();
                Receiver.SetStatus(GameErrorReport.TryGet(ex)?.Message ?? ex.GetBaseException().Message,
                    false, false, false, false, error: true);
                await BlankAsync();
                if (!closed) Reveal();
            }
            catch (Exception failure)
            {
                Fail(failure);
                if (!shown && failure is not OperationCanceledException) throw;
            }
        }
        finally
        {
            busy = false;
            if (closed) _ = ReleaseAsync();
        }
    }

    private async Task BlankAsync()
    {
        var settings = project.Engine.RuntimeDefaults(project.Title);
        var frame = new PreviewFrame(new(settings, StorySnapshot.Empty, SceneSnapshot.Empty), false, false);
        await Receiver.PrepareAsync(frame, lifetime.Token);
        lifetime.Token.ThrowIfCancellationRequested();
        Receiver.Present(frame);
    }

    private void Reveal()
    {
        if (shown) return;
        Receiver.Window.Show();
        shown = true;
    }

    private void Fail(Exception ex)
    {
        EngineDiagnostics.Trace("Lidara.UI", "preview: " + ex.Message);
        _ = CloseAsync();
    }

    public Task CloseAsync()
    {
        if (!closed)
        {
            closed = true;
            timer.Stop();
            timer.Tick -= Tick;
            lifetime.Cancel();
            // The active command owns the worker and any decoded pixels
            // until its continuation reaches finally on this dispatcher.
            if (!busy) _ = ReleaseAsync();
        }
        return released.Task;
    }

    private async Task ReleaseAsync()
    {
        try { await Run.DisposeAsync(); released.TrySetResult(); }
        catch (Exception ex) { released.TrySetException(ex); }
        finally { lifetime.Dispose(); Closed?.Invoke(); }
    }
}
#endif
