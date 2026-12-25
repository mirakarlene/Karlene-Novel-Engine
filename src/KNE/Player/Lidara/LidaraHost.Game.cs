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
    private bool inMenu, loading, pressed;
    private string? pressedButton;
    private string focused = "start";
    private PageItem[] items = [];
    private SceneResources resources = SceneResources.Empty;
    private PresentationArea Area => new(language, launch.Project.Engine.Window.Width, launch.Project.Engine.Window.Height);

    private async Task PublishMenuAsync(CancellationToken token, bool splash = false)
    {
        generation = surface.BeginPlayback(display.Metrics, project: launch.Project.Path, dialogue: dialogue);
        version = 1;
        var project = launch.Project;
        var engine = project.Engine;
        var game = engine.Game;
        loading = splash;
        items = loading ? GamePages.Loading("Загрузка проекта") :
            ScreenLayouts.CreateDefaults(engine.Theme).Find("main_menu")!.Elements.Select(e =>
            new PageItem(e.Id, e.Type, e.Action, e.Text switch
            {
                "{{title}}" => project.Title,
                "{{subtitle}}" => game.Subtitle,
                "{{start_label}}" => game.StartLabel,
                "{{continue_label}}" => game.ContinueLabel,
                "{{exit_label}}" => game.ExitLabel,
                _ => e.Text
            }, e.X, e.Y, e.Width, e.Height, e.FontSize, e.Opacity,
                e.Type != "button" || e.Action is "start" or "exit") { SourceId = e.Id }).ToArray();
        var snapshot = new RuntimeSnapshot(new(project.Title, engine.Window.Width, engine.Window.Height,
            engine.Theme.BackgroundColor), StorySnapshot.Empty, SceneSnapshot.Empty);
        await stream.ConfirmAsync(generation, version, Area, _ => Task.FromResult(snapshot), token);
        token.ThrowIfCancellationRequested();
        inMenu = true;
        focused = "start";
        playback.Restart();
        Paint(metrics: true);
        if (!loading) Trace("menu");
    }

    private void Paint(bool force = false, bool metrics = false)
    {
        if (closing || stream.Current == null || busy && !metrics) return;
        surface.Elapsed = playback.Elapsed;
        if (inMenu)
            resources = resources with { Project = launch.Project.Path, HideDialogue = true,
                Modal = menu.Build(loading ? "loading" : "main_menu", items, theme, focused) };
        if (force) surface.Invalidate();
        bool painted = metrics && surface.Resize(++resize, Window.Metrics(), theme, resources);
        if (!painted) painted = surface.Paint(theme, resources);
        Observe();
        if (painted && inMenu) menu.Accept(Window.Presented!, resources.Modal);
        pump!.Arm(surface.CanInteract ? surface.Deadline - playback.Elapsed : null);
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
                if (input.Action == WindowAction.Resize && !busy) Paint(metrics: true);
                return;
            case WindowAction.Repaint:
                Paint(force: true);
                return;
        }
        if (!visible || loading || busy || !surface.CanInteract || Window.Presented is not { } frame) return;
        var key = input.Key switch
        {
            WindowKey.Enter => UiKey.Enter,
            WindowKey.Space => UiKey.Space,
            WindowKey.Tab or WindowKey.Down or WindowKey.Up => UiKey.Tab,
            _ => (UiKey?)null
        };
        bool shift = input.Shift || input.Key == WindowKey.Up;
        bool keyboard = input.Action == WindowAction.Key && !input.Repeat;
        if (inMenu)
        {
            string? action = null;
            var (x, y) = frame.Projection.Logical(input.X, input.Y);
            string? Button() => items.FirstOrDefault(b => b.Enabled && b.Type == "button" && x >= b.X &&
                x < b.X + b.Width && y >= b.Y && y < b.Y + b.Height)?.Action;
            if (input.Action == WindowAction.Press) pressedButton = Button();
            if (input.Action == WindowAction.Release)
            {
                if (pressedButton != null && pressedButton == Button()) action = menu.Click(frame, input.X, input.Y);
                pressedButton = null;
            }
            if (keyboard && key.HasValue)
            {
                action = menu.Key(frame, key.Value, shift);
                if (key == UiKey.Tab)
                {
                    focused = menu.Frame.Nodes.FirstOrDefault(n => n.Id == menu.Focus).Key ?? focused;
                    Paint();
                }
            }
            if (action == "exit") _ = CloseAsync();
            if (action == "start") Dispatch(new SessionCommand.Start());
            return;
        }

        if (surface.Dialogue is not { } current) return;
        bool line = stream.Current?.Snapshot.Story.Kind == "dialogue";
        if (input.Action == WindowAction.Press)
        {
            pressed = line || dialogue.Press(current, input.X, input.Y);
            return;
        }
        SessionCommand? command = null;
        if (input.Action == WindowAction.Release && pressed)
        {
            pressed = false;
            command = line ? new SessionCommand.Advance() : dialogue.ReleaseCommand(current, input.X, input.Y);
        }
        if (keyboard && key.HasValue)
            command = line && key is UiKey.Enter or UiKey.Space ? new SessionCommand.Advance()
                : dialogue.Key(current, key.Value, shift);
        if (command != null) Dispatch(command);
        else if (keyboard || input.Action == WindowAction.Wheel && dialogue.Scroll(current, input.X, input.Y, input.Steps))
            Paint();
    }

    private void Dispatch(SessionCommand command)
    {
        // Only a single turn can own IPC. Do not enqueue more input against
        // a picture that the next worker reply will invalidate.
        busy = true;
        pressed = false;
        pressedButton = null;
        pending = TurnAsync(command, lifetime.Token);
    }

    private async Task TurnAsync(SessionCommand command, CancellationToken token)
    {
        try
        {
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            var feature = command switch
            {
                SessionCommand.Start => GameFeature.Menu,
                SessionCommand.Advance => GameFeature.Dialogue,
                SessionCommand.Choose => GameFeature.Choice,
                _ => throw new PlayerShellException("Команда не входит в минимальный маршрут.")
            };
            if (!admission.Features.HasFlag(feature)) throw new PlayerShellException("Недоступная команда проекта.");
            if (command is SessionCommand.Start && owner == null) await PrepareWorkerAsync(false, token);
            var update = await stream.ExecuteAsync(generation, ++version, Area, runtime!, command, token);
            token.ThrowIfCancellationRequested();
            if (update is not { } confirmed) return;
            if (command is SessionCommand.Choose choice) Trace($"selected-{choice.Option}");
            if (confirmed.State.ReturnToMenu)
            {
                // Never overlap two workers. Retire this one before publishing
                // the fresh menu. Another Start creates a clean VM on demand.
                await owner!.DisposeAsync();
                owner = null;
                runtime = null;
                token.ThrowIfCancellationRequested();
                await PublishMenuAsync(token);
                return;
            }
            string kind = confirmed.State.Snapshot.Story.Kind;
            if (kind is not ("dialogue" or "choice"))
                throw new PlayerShellException($"Неожиданное состояние проекта {kind}.");
            inMenu = false;
            resources = SceneResources.Empty with { Project = launch.Project.Path };
            Paint(metrics: true);
            Trace(kind);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { Fail(ex); }
        finally { busy = false; }
    }
}
