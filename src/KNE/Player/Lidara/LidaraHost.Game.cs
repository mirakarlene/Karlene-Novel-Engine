// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using KNE.Graphics.Abstractions;
using KNE.Graphics.Sdl;
using KNE.Player.UI;
using KNE.Rendering;
using Lidara.UI.Core;

namespace KNE;

internal sealed partial class LidaraHost
{
    private long generation, version, resize;
    private bool inMenu, pressed, typing;
    private string? page, pressedButton;
    private string focused = "start";
    private PageItem[] items = [];
    private SceneResources resources = SceneResources.Empty;
    private PresentationArea Area => new(language, launch.Project.Engine.Window.Width, launch.Project.Engine.Window.Height);
    private GameScreenSession? screens;
    private bool Full => admission.Version is "A-full" or GameExtensionProfile.Version;
    private TimeSpan? expires;
    private bool autoAdvance;
    private int? footer;
    private GameRollbackHistory rollback = null!;

    private async Task PublishMenuAsync(CancellationToken token, bool splash = false)
    {
        StopAudio();
        theme = theme with { Footer = [] };
        rollback.Clear();
        generation = surface.BeginPlayback(display.Metrics, Rate, project: launch.Project.Path, dialogue: dialogue);
        version = 1;
        var project = launch.Project;
        var snapshot = new RuntimeSnapshot(new(project.Title, project.Engine.Window.Width, project.Engine.Window.Height,
            project.Engine.Theme.BackgroundColor), StorySnapshot.Empty, SceneSnapshot.Empty);
        await stream.ConfirmAsync(generation, version, Area, _ => Task.FromResult(snapshot), token);
        token.ThrowIfCancellationRequested();
        gameFrame = null;
        inMenu = true;
        expires = null;
        autoAdvance = false;
        playback.Restart();
        OpenPage(splash ? "loading" : "main_menu", "start");
    }

    private OutputFault? pendingLoss;
    private bool minimized;

    // A native upload may fail outside Present. Reject late reports from retired
    // windows and defer replay until a complete, non-minimized frame is available.
    internal void ReportLoss(KNE.Graphics.Output.SceneWindow sender, OutputFault fault)
    {
        if (closing || surface.Active != sender) return;
        if (pendingLoss?.Loss != OutputLoss.Device) pendingLoss = fault;
    }

    private void CancelPointer()
    {
        pressed = false;
        pressedButton = null;
        dialogue?.AutomationRoot?.Input.CancelPress();
        menu?.AutomationRoot?.Input.CancelPress();
    }

    private void Paint(bool force = false, bool metrics = false)
    {
        if (closing || stream.Current == null || busy && !metrics && prompt == null) return;
        surface.Elapsed = playback.Elapsed;
        // Keep resource identity stable across animation samples. A new
        // object would force the renderer to rebuild static dialogue content.
        if (page != null || resources.Modal.Length != 0 || resources.Project != launch.Project.Path ||
            resources.Revision != imageVersion)
            resources = SceneResources.Empty with { Project = launch.Project.Path, Revision = imageVersion,
                Screens = screens?.Screens ?? SceneResources.Empty.Screens,
                HideDialogue = page is not (null or "permission" or "extension") };
        // Both the GPU image key and the scene resource table must name
        // the same revision. The slot list is the sole texture owner here.
        if (page == "saves") resources = resources with { Images = thumbnails };
        if (page != null)
            resources = resources with { Modal = page=="extension" ? menu.BuildExtension(screens!.View!,theme) : menu.Build(page, items, theme, focused) };
        if (force) surface.Invalidate();
        bool painted;
        int first = surface.Attempts.Count;
        try
        {
            // A timer or expose can beat SDL's minimize/resize event. Never
            // present into a zero extent or spend a recovery on that race.
            var view = Window.Metrics();
            metrics |= view != Window.View;
            if (view.Width <= 0 || view.Height <= 0)
            {
                // The game timer and scene clock must share the same suspension.
                minimized = true;
                playback.Stop();
                CancelPointer();
                surface.Resize(++resize, default, theme, resources);
                DetachAutomation();
                pump!.Arm(null);
                return;
            }
            if (minimized)
            {
                minimized = false;
                metrics = true;
                if (page == null) playback.Start();
            }
            if (uploadPreviews && pendingLoss == null)
            {
                var target = Window;
                try { target.ReplaceImages(previewImages); }
                catch (OutputFault error) { ReportLoss(target, error); }
            }
            if (pendingLoss is { } loss)
            {
                pendingLoss = null;
                surface.Recover(loss, view, theme, resources,
                    uploadPreviews ? () => Window.ReplaceImages(previewImages) : null);
                painted = true;
            }
            else
            {
                painted = metrics && surface.Resize(++resize, view, theme, resources);
                if (!painted) painted = surface.Paint(theme, resources);
            }
            uploadPreviews = false;
        }
        finally
        {
            for (int i = first; i < surface.Attempts.Count; i++)
            {
                var attempt = surface.Attempts[i];
                Trace($"output-{attempt.Stage} {attempt.Api} {attempt.Error}");
            }
        }
        if (first != surface.Attempts.Count && observed == Window)
        {
            // A repaired swapchain can retain the HWND and story revision.
            // Renew the input lease even then, without resetting text or focus.
            CancelPointer();
            DetachAutomation();
        }
        Observe();
        if (painted)
        {
            if (page != null) menu.Accept(Window.Presented!, resources.Modal);
            bool text = page is "saves" or "extension" || page == null && stream.Current.ShowInput;
            if (typing != text) Window.TextInput(typing = text);
            if (visible) PublishAutomation();
        }
        // Keep one authoritative deadline. Animation samples never advance
        // the worker and a late paint cannot submit the same timeout twice.
        if (page != null || !surface.CanInteract) pump!.Arm(null);
        else
        {
            var elapsed = playback.Elapsed;
            pump!.Arm(surface.Deadline - elapsed, expires - elapsed);
        }
    }

    private bool Expire()
    {
        if (busy || page != null || expires == null || playback.Elapsed < expires || !surface.CanInteract) return false;
        var story = stream.Current!.Snapshot.Story;
        double? duration = story.ChoiceTimer?.RemainingSeconds ?? story.RemainingSeconds;
        Dispatch(duration is double seconds ? new SessionCommand.Tick(seconds) : new SessionCommand.Advance());
        return true;
    }

    internal void Input(WindowInput input)
    {
        ProcessInput(input);
        if (inputTrace != null && !closing && input.Action is not (WindowAction.Move or WindowAction.Repaint))
            TraceInput(input.Action.ToString());
    }

    private void ProcessInput(WindowInput input)
    {
        if (closing || surface.Active != observed) return;
        switch (input.Action)
        {
            case WindowAction.Close:
                _ = CloseAsync();
                return;
            case WindowAction.Blur:
            case WindowAction.Resize:
                CancelPointer();
                if (input.Action == WindowAction.Resize && (!busy || prompt != null)) Paint(force: true, metrics: true);
                return;
            case WindowAction.Repaint:
                if (!Expire()) Paint(force: true);
                return;
        }
        if (!visible || page == "loading" || busy && prompt == null || !surface.CanInteract ||
            Window.Presented is not { } frame || Expire()) return;
        var key = page == "extension" ? WindowPump.ExtensionKey(input.Key) : WindowPump.Key(input.Key);
        bool shift = input.Shift || input.Key == WindowKey.Up;
        bool keyboard = input.Action == WindowAction.Key && !input.Repeat;
        if (page != null)
        {
            PageInput(input, frame, keyboard ? key : null, shift);
            return;
        }

        if (surface.Dialogue is not { } current) return;
        var story = stream.Current!.Snapshot.Story;
        if (Full && keyboard && !story.HasTextInput())
        {
            if (input.Key == WindowKey.Escape) { OpenPage("pause", "resume"); return; }
            if (input.Key == WindowKey.PageUp) { Rewind(); return; }
        }
        if (input.Action == WindowAction.Text && dialogue.Insert(current, input.Text!)) { Paint(); return; }
        if (input.Action == WindowAction.Move)
        {
            long revision = dialogue.LocalRevision;
            if (story.Kind == "choice") dialogue.Hover(current, input.X, input.Y);
            else dialogue.HoverInline(current, surface.TargetAt(input.X,input.Y), input.X, input.Y);
            if (revision != dialogue.LocalRevision) Paint();
            return;
        }
        if (input.Action == WindowAction.Press)
        {
            pressed = dialogue.Press(current, input.X, input.Y);
            if (!pressed && story.CanAdvance) pressedButton = "advance";
            return;
        }
        SessionCommand? command = null;
        if (input.Action == WindowAction.Release)
        {
            if (pressed) command = dialogue.ReleaseCommand(current, input.X, input.Y);
            else if (pressedButton == "advance" && story.CanAdvance) command = new SessionCommand.Advance();
            pressed = false;
            pressedButton = null;
        }
        if (keyboard && key.HasValue)
            command = story.CanAdvance && key is UiKey.Enter or UiKey.Space && dialogue.Focused == 0
                ? new SessionCommand.Advance() : dialogue.Key(current, key.Value, shift);
        if (footer != null) HandleFooter();
        else if (command != null) Dispatch(command);
        else if (keyboard || input.Action == WindowAction.Release ||
            input.Action == WindowAction.Wheel && dialogue.Scroll(current, input.X, input.Y, -input.Steps))
            Paint();
    }

    private void Dispatch(SessionCommand command)
    {
        var story = stream.Current!.Snapshot.Story;
        var allowed = command switch
        {
            SessionCommand.Start when inMenu || page == "pause" => GameFeature.Menu,
            SessionCommand.Advance when story.CanAdvance => GameFeature.Dialogue,
            SessionCommand.Choose choice when stream.Current.Answers.Any(a => a.Select() == choice) => GameFeature.Choice,
            SessionCommand.Tick when story.NeedsTick => GameFeature.Timer,
            SessionCommand.Submit when story.HasTextInput() => GameFeature.Input,
            _ => (GameFeature)0
        };
        if (allowed == 0 || !admission.Features.HasFlag(allowed)) return;
        RunExclusive(ct => ExecuteAsync(command, ct));
    }

    // One writer owns the transport, history and slot operations. A pending
    // worker consent request may only resolve its own modal, never start a turn.
    private void RunExclusive(Func<CancellationToken,Task> action)
    {
        if (closing || busy) return;
        busy = true;
        pressed = false;
        pressedButton = null;
        pending = RunAsync();
        async Task RunAsync()
        {
            try
            {
                await Task.Yield();
                lifetime.Token.ThrowIfCancellationRequested();
                await action(lifetime.Token);
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (Exception ex) { Fail(ex); }
            finally
            {
                busy = false;
                ApplyEditorChanges();
            }
        }
    }

    private async Task ExecuteAsync(SessionCommand command, CancellationToken token)
    {
        if (command is SessionCommand.Start)
        {
            if (!inMenu)
            {
                await RetireAsync();
                generation = surface.BeginPlayback(display.Metrics, Rate, project: launch.Project.Path, dialogue: dialogue);
                version = 0;
                playback.Restart();
                autoAdvance = false;
            }
            if (owner == null) await PrepareWorkerAsync(false, token);
            rollback.Clear();
        }
        GameCheckpoint? before = null;
        if (Full && command is not SessionCommand.Start && stream.Current!.Snapshot.Story.Kind is "dialogue" or "choice")
        {
            before = await owner!.Session.CaptureCheckpointAsync(token);
            if (screens!=null) before=await screens.CaptureAsync(before,token);
        }
        var update = await stream.ExecuteAsync(generation, ++version, Area, runtime!, command, token);
        token.ThrowIfCancellationRequested();
        if (update is not { } confirmed) return;
        if (command is SessionCommand.Choose choice) Trace($"selected-{choice.Option}");
        if (command is SessionCommand.Tick) Trace("timeout");
        if (confirmed.State.Snapshot.Story is { Completed: true, EndAction: "restart" })
        {
            if (!admission.Features.HasFlag(GameFeature.Restart))
                throw new PlayerShellException("Перезапуск не разрешён для этого проекта.");
            await RestartAsync(token);
            return;
        }
        if (confirmed.State.ReturnToMenu)
        {
            await RetireAsync();
            await PublishMenuAsync(token);
            return;
        }
        if (before != null) rollback.Push(before);
        if (confirmed.State.Snapshot.PluginScreens is [var screen] && screens!=null)
        {
            await screens.ShowAsync(screen, token);
            token.ThrowIfCancellationRequested();
        }
        PresentStory(confirmed.State);
    }

    private async Task RestartAsync(CancellationToken token)
    {
        Trace("restarting");
        pump!.Arm(null);
        CancelPointer();
        DetachAutomation();
        ReleasePreviews();
        await RetireAsync();
        token.ThrowIfCancellationRequested();

        // The reviewed project is immutable. A different script or plugin
        // requires a fresh selection, never an implicit switch in this role.
        var check = await Task.Run(() => PlayerCompatibility.Read(launch.Project, EngineLaunch.PluginsEnabled, token), token);
        if (check.Game != admission || check.Plugins is not { Length: 0 })
            throw new PlayerShellException("Проект изменился. Запустите его заново из редактора.");
        menu.Dispose();
        dialogue.Dispose();
        menu = new(display.Metrics, theme.Font, language, () => Window.Presented);
        dialogue = surface.CreateDialogue();
        if (Full) dialogue.FooterInvoked += index => footer = index;
        slots = [];
        selected = null;
        footer = null;
        resources = SceneResources.Empty;
        display.ClearTextCache();
        InitializeServices();
        await PrepareWorkerAsync(false, token);
        await PublishMenuAsync(token);
        Trace("restarted");
    }

    private async Task StopScreensAsync()
    {
        if (screens is not {} current) return;
        screens=null;
        try { current.Close(menu); }
        finally { await current.DisposeAsync(); }
    }

    private async Task RetireAsync()
    {
        StopAudio();
        await StopScreensAsync();
        if (owner != null) await owner.DisposeAsync();
        owner = null;
        runtime = null;
    }

    private static double AutoDelay(StorySnapshot story) => Math.Clamp(.8 + InlineText.Parse(story.Text).Text.Length * .025, .8, 5);

    private void PresentStory(PresentedState state)
    {
        var story = state.Snapshot.Story;
        if (story.Kind is not ("dialogue" or "choice" or "input"))
            throw new PlayerShellException($"Неожиданное состояние проекта {story.Kind}.");
        inMenu = false;
        gameFrame = null;
        page = null;
        playback.Start();
        var seconds = story.ChoiceTimer?.RemainingSeconds ?? story.RemainingSeconds ??
            (autoAdvance && story.CanAdvance ? AutoDelay(story) : (double?)null);
        expires = seconds.HasValue ? playback.Elapsed + TimeSpan.FromSeconds(seconds.Value) : null;
        SyncAudio(state.Snapshot.Visuals);
        RefreshFooter();
        // Suspend the clock before arming the timer for the first time.
        // No story input may slip through beneath an opening modal.
        if (screens?.View!=null) OpenPage("extension","");
        else Paint(force: true, metrics: true);
        Trace(story.Kind);
    }
}
