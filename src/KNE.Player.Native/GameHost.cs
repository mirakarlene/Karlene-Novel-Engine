// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Threading.Channels;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using KNE.Player.UI;
using KNE.Rendering;
using Lidara.UI.Core;

namespace KNE.Player.Native;

// One owner for SDL, the retained controls and the session. A pending turn
// blocks new commands, never the STA that must handle a close or a resize.
internal sealed class GameHost(GameProject project, OutputMode api, string? verification)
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
        using var page = menu = new(display.Metrics, theme.Font, "ru", () => Window.Presented);
        long generation = surface.BeginPlayback(display.Metrics, project: project.Root, dialogue: dialogue);
        var area = new PresentationArea("ru", size.Width, size.Height);
        long version = 0;
        await using var worker = new WorkerSession(project);
        using var pump = new WindowPump(Window, Input, error => { failure = error; lifetime.Cancel(); });
        try
        {
            var preparing = worker.PrepareAsync(token);
            if (verification == "--verify-close") ControlRoute.Close();
            await preparing;
            token.ThrowIfCancellationRequested();
            await stream.ConfirmAsync(generation, ++version, area, _ => Task.FromResult(worker.Snapshot), token);
            while (!token.IsCancellationRequested)
            {
                if (verification == "--verify") ControlRoute.CheckSize(Window, version);
                pump.BeginInputScope();
                ready = true;
                Paint();
                if (version == 1 && verification == null) Window.Show();
                if (verification != null)
                {
                    if (Window.Presented == null || (InMenu ? menu.FocusedAction != "start" : surface.Dialogue == null))
                        throw new InvalidOperationException("The frame is not interactive");
                    if (verification == "--verify-disconnect") worker.CompleteRequests();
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
        }
        if (failure != null) throw failure;
        if (verification != null && (!closeReceived || version != (verification == "--verify" ? 7 : 0)))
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
        var resources = SceneResources.Empty with { Project = project.Root, HideDialogue = InMenu };
        if (InMenu)
            resources = resources with { Modal = menu.Build("main_menu", items, theme, menu.FocusedAction ?? "start") };
        surface.Invalidate();
        var metrics = Window.Metrics();
        if (!surface.Resize(++resize, metrics, theme, resources) && !surface.Paint(theme, resources)) return;
        if (InMenu) menu.Accept(Window.Presented!, resources.Modal);
    }

    private void Input(WindowInput input)
    {
        if (input.Action == WindowAction.Close) { closeReceived = true; lifetime.Cancel(); return; }
        if (input.Action == WindowAction.Blur)
        {
            pressed = advance = false;
            pressedButton = null;
            dialogue.AutomationRoot?.Input.CancelPress();
            menu.AutomationRoot?.Input.CancelPress();
            return;
        }
        if (!ready || input.Repeat || lifetime.IsCancellationRequested) return;
        if (input.Action is WindowAction.Repaint or WindowAction.Resize) { Paint(); return; }
        if (!surface.CanInteract || Window.Presented is not { } shown) return;
        var key = input.Action == WindowAction.Key ? WindowPump.Key(input.Key) : null;
        bool shift = input.Shift || input.Key == WindowKey.Up;
        SessionCommand? command = null;
        if (InMenu)
        {
            var point = shown.Projection.Logical(input.X, input.Y);
            if (input.Action == WindowAction.Press) { pressedButton = menu.Frame.Hit(point.X, point.Y)?.Key; return; }
            var action = key.HasValue ? menu.Key(shown, key.Value, shift) :
                input.Action == WindowAction.Release && pressedButton != null &&
                pressedButton == menu.Frame.Hit(point.X, point.Y)?.Key ? menu.Click(shown, input.X, input.Y) : null;
            if (input.Action == WindowAction.Release) pressedButton = null;
            if (action == "exit") { lifetime.Cancel(); return; }
            if (action == "start") command = new SessionCommand.Start();
        }
        else if (surface.Dialogue is { } current)
        {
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
                    ? new SessionCommand.Advance() : dialogue.Key(current, key.Value, shift);
            if (input.Action == WindowAction.Wheel && dialogue.Scroll(current, input.X, input.Y, -input.Steps)) Paint();
        }
        if (command != null)
        {
            ready = false;
            pressedButton = null;
            pressed = advance = false;
            if (!commands.Writer.TryWrite(command)) throw new InvalidOperationException("Duplicate session command");
        }
        else if (key.HasValue || input.Action == WindowAction.Release) Paint();
    }
}
