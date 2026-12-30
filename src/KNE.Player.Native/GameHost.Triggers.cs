// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using KNE.Graphics.Sdl;

namespace KNE.Player.Native;

internal sealed partial class GameHost
{
    private readonly SceneTriggerInput events = new();
    private TimeSpan? continueTurn;
    private readonly Dictionary<long, TimeSpan> interrupted = [];

    private void UpdateTriggers()
    {
        if (HasPage || frameLocked || Embedded) events.Reset();
        else
        {
            var snapshot = stream.Current!.Snapshot;
            events.Update(snapshot.Visuals.Scene?.Visit ?? 0, snapshot.Story);
        }
        pump.TriggerInput = events.Active;
    }

    private bool DispatchPending()
    {
        if (!ready || !events.Active || HasPage || Embedded || events.Take() is not { } signal) return false;
        pressed = advance = false;
        dialogue.AutomationRoot?.Input.CancelPress();
        Send(signal);
        return true;
    }

    private bool ButtonTrigger(string? id) => id != null && ready && events.Active && !HasPage && !Embedded &&
        events.Emit(new("button", Button:id)) && DispatchPending();

    private bool TriggerInput(WindowInput input)
    {
        if (!events.Active || HasPage || Embedded || frameLocked) return false;
        events.Release(input);
        if (!ready || surface.InTransition) return false;
        var now = elapsed.Elapsed;
        bool handled = false;
        switch (input.Action)
        {
            case WindowAction.Repaint:
                events.Tick(now);
                break;
            case WindowAction.Focus:
                events.Emit(new("focus", Button:"gained"));
                break;
            case WindowAction.Resize:
                UpdateBounds();
                var size = Window.Metrics();
                events.Resize(now, size.Width, size.Height);
                break;
            case WindowAction.Key when !typing && !input.Repeat:
                handled = events.Key(input, now);
                if (!handled && input.Key is WindowKey.Enter or WindowKey.Space &&
                    stream.Current!.Snapshot.Story.Kind == "wait") return ButtonTrigger("next");
                break;
            case WindowAction.Press or WindowAction.Release or WindowAction.Move or WindowAction.Wheel or WindowAction.PointerLeave:
                if (Window.Presented is not { } shown) return false;
                var point = shown.Projection.Logical(input.X, input.Y);
                // The preview toolbar belongs to the editor. Its pointer
                // actions must never count as a click inside the game.
                if (panel != null && point.Y >= 720 && input.Action != WindowAction.PointerLeave) return false;
                handled = events.Mouse(input, now, point.X, point.Y);
                if (!handled && input.Action == WindowAction.Release && !input.MiddleButton && !input.RightButton &&
                    stream.Current!.Snapshot.Story.Kind == "wait") return ButtonTrigger("next");
                break;
        }
        if (DispatchPending()) return true;
        if (events.Deadline != null && input.Action is WindowAction.Key or WindowAction.Press or WindowAction.Release)
            Paint();
        return handled;
    }

    private void RememberTurn(SessionCommand command, StorySnapshot previous, StorySnapshot current)
    {
        // A background subscription can temporarily take over the screen.
        // On return resume the original timer instead of granting a full turn.
        if (command is SessionCommand.Trigger && previous.PresentationId > 0)
            interrupted[previous.PresentationId] = elapsed.Elapsed - turnStart;
        if (interrupted.Remove(current.PresentationId, out var spent)) continueTurn = spent;
        if (current.Completed || command is SessionCommand.Start) interrupted.Clear();
    }
}
