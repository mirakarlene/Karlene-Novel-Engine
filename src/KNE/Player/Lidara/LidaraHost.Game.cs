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
    private bool Full => admission.Version == "A-full";
    private TimeSpan? expires;
    private bool autoAdvance;
    private int? footer;
    private GameRollbackHistory rollback = null!;

    private async Task PublishMenuAsync(CancellationToken token, bool splash = false)
    {
        StopAudio();
        theme = theme with { Footer = [] };
        rollback.Clear();
        generation = surface.BeginPlayback(display.Metrics, project: launch.Project.Path, dialogue: dialogue);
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

    private void Paint(bool force = false, bool metrics = false)
    {
        if (closing || stream.Current == null || busy && !metrics && prompt == null) return;
        surface.Elapsed = playback.Elapsed;
        // Keep resource identity stable across animation samples. A new
        // object would force the renderer to rebuild static dialogue content.
        if (page != null || resources.Modal.Length != 0 || resources.Project != launch.Project.Path ||
            resources.Revision != imageVersion)
            resources = SceneResources.Empty with { Project = launch.Project.Path, Revision = imageVersion,
                HideDialogue = page != null && page != "permission" };
        // Both the GPU image key and the scene resource table must name
        // the same revision. The slot list is the sole texture owner here.
        if (page == "saves") resources = resources with { Images = thumbnails };
        if (page != null)
            resources = resources with { Modal = menu.Build(page, items, theme, focused) };
        if (force) surface.Invalidate();
        bool painted = metrics && surface.Resize(++resize, Window.Metrics(), theme, resources);
        if (!painted) painted = surface.Paint(theme, resources);
        Observe();
        if (painted)
        {
            if (page != null) menu.Accept(Window.Presented!, resources.Modal);
            bool text = page == "saves" || page == null && stream.Current.ShowInput;
            if (typing != text) Window.TextInput(typing = text);
            PublishAutomation();
        }
        // Keep one authoritative deadline. Animation samples never advance
        // the worker and a late paint cannot submit the same timeout twice.
        var next = page == null && surface.CanInteract ? surface.Deadline : null;
        if (page == null && surface.CanInteract && expires is { } due && (next == null || due < next)) next = due;
        pump!.Arm(next - playback.Elapsed);
    }

    private bool Expire()
    {
        if (busy || page != null || expires == null || playback.Elapsed < expires || !surface.CanInteract) return false;
        var story = stream.Current!.Snapshot.Story;
        double? duration = story.ChoiceTimer?.RemainingSeconds ?? story.RemainingSeconds;
        Dispatch(duration is double seconds ? new SessionCommand.Tick(seconds) : new SessionCommand.Advance());
        return true;
    }

    private void Input(WindowInput input)
    {
        if (closing) return;
        switch (input.Action)
        {
            case WindowAction.Close:
                _ = CloseAsync();
                return;
            case WindowAction.Blur:
            case WindowAction.Resize:
                pressed = false;
                pressedButton = null;
                if (input.Action == WindowAction.Resize && (!busy || prompt != null)) Paint(force: true, metrics: true);
                return;
            case WindowAction.Repaint:
                if (!Expire()) Paint(force: true);
                return;
        }
        if (!visible || page == "loading" || busy && prompt == null || !surface.CanInteract ||
            Window.Presented is not { } frame || Expire()) return;
        var key = input.Key switch
        {
            WindowKey.Enter => UiKey.Enter, WindowKey.Space => UiKey.Space,
            WindowKey.Tab or WindowKey.Down or WindowKey.Up => UiKey.Tab,
            WindowKey.Escape => UiKey.Escape, WindowKey.Backspace => UiKey.Backspace,
            WindowKey.Delete => UiKey.Delete, WindowKey.Left => UiKey.Left, WindowKey.Right => UiKey.Right,
            WindowKey.Home => UiKey.Home, WindowKey.End => UiKey.End,
            _ => (UiKey?)null
        };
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
            finally { busy = false; }
        }
    }

    private async Task ExecuteAsync(SessionCommand command, CancellationToken token)
    {
        if (command is SessionCommand.Start)
        {
            if (!inMenu)
            {
                await RetireAsync();
                generation = surface.BeginPlayback(display.Metrics, project: launch.Project.Path, dialogue: dialogue);
                version = 0;
                playback.Restart();
                autoAdvance = false;
            }
            if (owner == null) await PrepareWorkerAsync(false, token);
            rollback.Clear();
        }
        GameCheckpoint? before = null;
        if (Full && command is not SessionCommand.Start && stream.Current!.Snapshot.Story.Kind is "dialogue" or "choice")
            before = await owner!.Session.CaptureCheckpointAsync(token);
        var update = await stream.ExecuteAsync(generation, ++version, Area, runtime!, command, token);
        token.ThrowIfCancellationRequested();
        if (update is not { } confirmed) return;
        if (command is SessionCommand.Choose choice) Trace($"selected-{choice.Option}");
        if (command is SessionCommand.Tick) Trace("timeout");
        if (confirmed.State.ReturnToMenu)
        {
            await RetireAsync();
            await PublishMenuAsync(token);
            return;
        }
        if (before != null) rollback.Push(before);
        PresentStory(confirmed.State);
    }

    private async Task RetireAsync()
    {
        StopAudio();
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
        Paint(force: true, metrics: true);
        Trace(story.Kind);
    }
}
