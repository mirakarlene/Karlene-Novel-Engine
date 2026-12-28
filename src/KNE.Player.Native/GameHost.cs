// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Threading.Channels;
using System.Diagnostics;
using SDL;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using KNE.Player.UI;
using KNE.Rendering;
using Lidara.UI.Core;

namespace KNE.Player.Native;

// One owner for SDL, the retained controls and the session. A pending turn
// blocks new commands, never the STA that must handle a close or a resize.
internal sealed partial class GameHost(GameProject project, OutputMode api, string? verification)
{
    private readonly SceneSession stream = new();
    private readonly SceneTheme theme = new(Font: "Segoe UI");
    private readonly PageItem[] items = MainMenu(project);
    private readonly Channel<SessionCommand> commands = Channel.CreateBounded<SessionCommand>(1);
    private SurfaceHost surface = null!;
    private SceneWindow Window => (SceneWindow)surface.Active!;
    private LidaraDialogue dialogue = null!;
    private LidaraPage menu = null!;
    private CancellationTokenSource lifetime = null!;
    private Exception? failure;
    private long resize;
    private WindowPump pump = null!;
    private readonly Stopwatch elapsed = new();
    private TimeSpan turnStart;
    private readonly SceneResources resources = SceneResources.Empty with { Project = project.Root };
    private bool ready, pressed, advance, closeReceived;
    private string? pressedButton;
    private bool InMenu => stream.Current!.Snapshot.Story is { Kind: "idle" } or { EndAction: "menu" };

    internal async Task RunAsync(CancellationToken stop)
    {
        using var session = lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var token = lifetime.Token;
        if (verification != null) lifetime.CancelAfter(TimeSpan.FromSeconds(30));
        using var display = new SceneDisplay();
        var size = project.Window;
        using var output = surface = new(stream, api, (mode, ct) =>
            display.Open(mode, size.Title, size.Width, size.Height, ct, hidden: true));
        surface.Open([]);
        Console.WriteLine($"api {Window.Api}");
        using var view = dialogue = surface.CreateDialogue();
        dialogue.EditorLayout = true;
        using var page = menu = new(display.Metrics, theme.Font, "ru", () => Window.Presented);
        long generation = surface.BeginPlayback(display.Metrics, project: project.Root, dialogue: dialogue);
        var area = new PresentationArea("ru", size.Width, size.Height);
        long version = 0;
        await using var worker = new WorkerSession(project) { SystemRequest = RequestAsync };
        using var events = pump = new WindowPump(Window, Input, error => { failure = error; lifetime.Cancel(); }, playerInput: true);
        try
        {
            Attach();
            OpenProfile();
            var preparing = worker.PrepareAsync(token);
            if (verification == "--verify-close") ControlRoute.Close();
            await preparing;
            token.ThrowIfCancellationRequested();
            await stream.ConfirmAsync(generation, ++version, area, _ => Task.FromResult(worker.Snapshot), token);
            while (!token.IsCancellationRequested)
            {
                if (verification == "--verify") ControlRoute.CheckSize(Window, version, minimum);
                if (verification == "--verify-full" && version == 8) Window.Resize(minimum.Width, minimum.Height);
                UpdateBounds();
                if (InMenu) StopSound();
                // Playback time is monotonic across turns, the choice deadline
                // starts when this particular turn becomes interactive.
                elapsed.Start();
                turnStart = elapsed.Elapsed;
                pump.BeginInputScope();
                ready = true;
                Paint();
                if (version == 1 && verification == null) Window.Show();
                if (verification != null)
                {
                    if (worker.Snapshot.Story.Input != null && document?.Input.Caret == null)
                        throw new InvalidDataException("Missing IME caret");
                    if (Window.Presented == null || (InMenu ? menu.FocusedAction != "start" : surface.Dialogue == null))
                        throw new InvalidOperationException("The frame is not interactive");
                    if (verification == "--verify-disconnect") worker.CompleteRequests();
                    else if (verification == "--verify-uia")
                    {
                        Console.WriteLine($"uia {version} {hwnd}");
                        if (version is 2 or 6 or 7) ControlRoute.Enter();
                        if (version == 8) ControlRoute.Close();
                    }
                    else if (project.Full) ControlRoute.Full(version, worker.Snapshot, questions, reads, profile);
                    else ControlRoute.Next(version, worker.Snapshot);
                }
                // Losing the worker in an idle scene must not leave the
                // player waiting forever for input to discover the failure.
                var input = commands.Reader.ReadAsync(token).AsTask();
                if (await Task.WhenAny(input, worker.Exit) == worker.Exit)
                    throw new IOException("Lua-worker stopped while waiting for input.");
                var command = await input;
                await stream.ExecuteAsync(generation, ++version, area, worker, command, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            ready = false;
            lifetime.Cancel();
            prompt?.TrySetCanceled();
            Detach();
            CloseProfile();
        }
        if (failure != null) throw failure;
        long expected = verification switch { "--verify" => 7, "--verify-uia" => 8, "--verify-full" => 22, "--verify-prompt-close" => 7, _ => 0 };
        if (verification != null && (!closeReceived || version != expected))
            throw new InvalidOperationException("Unexpected termination of the control route");
        Console.WriteLine($"closed {version}");
    }

    private static PageItem[] MainMenu(GameProject project) => DefaultMenu.Items().Select(e =>
        new PageItem(e.Id, e.Type, e.Action, e.Text switch
        {
            "{{title}}" => project.Window.Title,
            "{{subtitle}}" => "Ваша история начинается здесь",
            "{{start_label}}" => "Начать игру",
            "{{continue_label}}" => "Продолжить",
            "{{exit_label}}" => "Выйти",
            _ => e.Text
        }, e.X, e.Y, e.Width, e.Height, e.FontSize, e.Opacity,
            e.Type != "button" || e.Action is "start" or "exit") { SourceId = e.Id }).ToArray();

    private void Paint()
    {
        if (!ready || lifetime.IsCancellationRequested) return;
        surface.Elapsed = elapsed.Elapsed;
        var scene = resources;
        if (prompt != null)
            scene = scene with { Modal = menu.Build("permission", Permission, theme,
                document != null && menu.FocusedAction == "yes" ? "yes" : "no") };
        else if (InMenu)
            scene = scene with { HideDialogue = true, Modal = menu.Build("main_menu", items, theme,
                menu.FocusedAction is "start" or "exit" ? menu.FocusedAction : "start") };
        surface.Invalidate();
        var metrics = Window.Metrics();
        if (metrics.Width <= 0 || metrics.Height <= 0)
        {
            elapsed.Stop();
            pump.Arm(null);
            ReleaseDocument();
            surface.Resize(++resize, default, theme, scene);
            return;
        }
        elapsed.Start();
        if (!surface.Resize(++resize, metrics, theme, scene) && !surface.Paint(theme, scene)) return;
        if (HasPage) menu.Accept(Window.Presented!, scene.Modal);
        PublishDocument();
        var story = stream.Current!.Snapshot.Story;
        pump.Arm(!HasPage && (story.ChoiceTimer != null || story.TextEffect != null) ? TimeSpan.FromSeconds(1d / 60) : null);
    }

    private bool Expire()
    {
        if (HasPage || stream.Current!.Snapshot.Story.ChoiceTimer is not { } timer ||
            (elapsed.Elapsed - turnStart).TotalSeconds < timer.RemainingSeconds) return false;
        Send(new SessionCommand.Tick(timer.RemainingSeconds));
        return true;
    }

    private void Send(SessionCommand command)
    {
        ready = false;
        pump.Arm(null);
        ReleaseDocument();
        if (!commands.Writer.TryWrite(command)) throw new InvalidOperationException("Duplicate session command");
    }

    private void PageAction(string? action)
    {
        if (prompt != null)
        {
            if (action is not ("yes" or "no")) return;
            ready = false;
            ReleaseDocument();
            var pending = prompt;
            prompt = null;
            pending.TrySetResult(action == "yes");
            return;
        }
        if (action == "exit") lifetime.Cancel();
        if (action == "start") Send(new SessionCommand.Start());
    }

    private void Input(WindowInput input)
    {
        if (input.Action == WindowAction.Close) { closeReceived = true; lifetime.Cancel(); return; }
        if (input.Action == WindowAction.Blur)
        {
            blurred = true;
            pressed = advance = false;
            pressedButton = null;
            if (typing && surface.Dialogue is { } currentInput) dialogue.ComposeInput(currentInput, null);
            if (typing) Window.TextInput(typing = false);
            document?.Input.Activate(false);
            dialogue.AutomationRoot?.Input.CancelPress();
            menu.AutomationRoot?.Input.CancelPress();
            return;
        }
        if (input.Action == WindowAction.Focus)
        {
            blurred = false;
            document?.Input.Activate(true);
        }
        if (!ready || lifetime.IsCancellationRequested || Expire()) return;
        if (input.Action == WindowAction.Focus) { Paint(); return; }
        if (input.Action == WindowAction.Key && (input.ScanCode == (int)SDL_Scancode.SDL_SCANCODE_F11 ||
            input.Alt && input.Key == WindowKey.Enter))
        {
            if (!input.Repeat) ToggleScreen();
            return;
        }
        if (input.Repeat && !typing) return;
        if (input.Action is WindowAction.Repaint or WindowAction.Resize)
        {
            if (input.Action == WindowAction.Resize) UpdateBounds();
            Paint();
            return;
        }
        if (!surface.CanInteract || Window.Presented is not { } shown) return;
        var key = input.Action == WindowAction.Key ? Key(input) : null;
        bool shift = input.Shift || input.Key == WindowKey.Up;
        SessionCommand? command = null;
        if (HasPage)
        {
            var point = shown.Projection.Logical(input.X, input.Y);
            if (input.Action == WindowAction.Press) { pressedButton = menu.Frame.Hit(point.X, point.Y)?.Key; return; }
            var action = key.HasValue ? menu.Key(shown, key.Value, shift) :
                input.Action == WindowAction.Release && pressedButton != null &&
                pressedButton == menu.Frame.Hit(point.X, point.Y)?.Key ? menu.Click(shown, input.X, input.Y) : null;
            if (input.Action == WindowAction.Release) pressedButton = null;
            PageAction(action);
        }
        else if (surface.Dialogue is { } current)
        {
            if (input.Action == WindowAction.Composition)
            {
                if (typing && dialogue.ComposeInput(current, string.IsNullOrEmpty(input.Text) ? null : input.Text))
                {
                    if (verification != null) Console.WriteLine("preedit");
                    Paint();
                }
                return;
            }
            if (input.Action == WindowAction.Text)
            {
                if (typing && dialogue.Insert(current, input.Text!)) Paint();
                return;
            }
            if (typing && document?.Input.Composing == true && input.Action == WindowAction.Key)
            {
                if (input.Key == WindowKey.Escape) { dialogue.ComposeInput(current, null); Paint(); }
                return;
            }
            if (pressed && input.Action == WindowAction.Move && typing)
            {
                var point = shown.Projection.Logical(input.X, input.Y);
                document?.Input.Drag(point.X, point.Y);
                Paint();
                return;
            }
            var canAdvance = stream.Current!.Snapshot.Story.CanAdvance;
            if (input.Action == WindowAction.Press)
            {
                pressed = dialogue.Press(current, input.X, input.Y);
                advance = !pressed && canAdvance;
                return;
            }
            if (input.Action == WindowAction.Release)
            {
                command = pressed ? dialogue.ReleaseCommand(current, input.X, input.Y) : advance ? new SessionCommand.Advance() : null;
                pressed = advance = false;
            }
            if (key.HasValue)
                command = canAdvance && key is UiKey.Enter or UiKey.Space && dialogue.Focused == 0
                    ? new SessionCommand.Advance() : dialogue.Key(current, key.Value, shift, input.Repeat, bridge);
            if (input.Action == WindowAction.Wheel && dialogue.Scroll(current, input.X, input.Y, -input.Steps)) Paint();
        }
        if (command != null) Send(command);
        else if (key.HasValue || input.Action == WindowAction.Release) Paint();
    }
}
