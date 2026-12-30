// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Numerics;
using KNE.Graphics.Sdl;

namespace KNE.Player.Native;

// Input belongs to one player and one visit. Never share partial sequences,
// button presses or timed callbacks with a restarted scene or another window.
internal sealed class SceneTriggerInput
{
    private readonly TriggerSignalQueue pending = new();
    private readonly HashSet<string> keys = new(StringComparer.Ordinal);
    private readonly List<string> sequence = [];
    private readonly Dictionary<string, List<Vector2>> paths = [];
    private readonly Dictionary<string, (TimeSpan Time, Vector2 Point)> clicks = [];
    private readonly List<(TimeSpan Due, TriggerSignal Signal)> holds = [];
    private readonly HashSet<string> suppress = [];
    private TriggerSettings[] subscriptions = [];
    private string[][] sequences = [];
    private long visit;
    private Vector2? pointer;
    private TimeSpan? resizeEnd;
    private TriggerSignal? resize;
    private TimeSpan? clickEnd;
    private Vector2 clickPoint;

    internal bool Active => subscriptions.Length != 0;
    internal TimeSpan? Deadline
    {
        get
        {
            TimeSpan? next = resizeEnd;
            if (clickEnd is { } click && (next == null || click < next)) next = click;
            foreach (var hold in holds)
                if (next == null || hold.Due < next) next = hold.Due;
            return next;
        }
    }

    internal void Reset()
    {
        subscriptions = [];
        sequences = [];
        pending.Clear();
        CancelPresses();
        resizeEnd = null;
        resize = null;
    }

    private void CancelPresses()
    {
        keys.Clear();
        sequence.Clear();
        clicks.Clear();
        paths.Clear();
        holds.Clear();
        suppress.Clear();
        pointer = null;
        clickEnd = null;
    }

    internal void Update(long scene, StorySnapshot story)
    {
        if (scene != visit || story.Triggers.IsEmpty)
        {
            Reset();
            visit = scene;
        }
        if (story.Triggers.IsEmpty) return;
        var next = story.Triggers.Select(t => new TriggerSettings(t)).ToArray();
        if (subscriptions.SequenceEqual(next)) return;
        CancelPresses();
        resizeEnd = null;
        subscriptions = next;
        sequences = next.Where(t => t.Kind == "sequence").Select(t => TriggerSettings.NormalizeSequence(t.Keys))
            .Distinct().Select(s => s.Split(',')).ToArray();
    }

    internal bool Emit(TriggerSignal signal)
    {
        if (!subscriptions.Any(t => t.Matches(signal))) return false;
        pending.Enqueue(visit, signal);
        return true;
    }

    internal SessionCommand.Trigger? Take()
    {
        // Several kinds may match a single sample. Recheck after each IPC
        // reply because the preceding signal may have removed a subscription.
        while (pending.TryTake(visit, out var s))
            if (subscriptions.Any(t => t.Matches(s)))
                return new(s.Kind, s.Keys, s.Button, s.X, s.Y, s.PreviousX, s.PreviousY, s.Elapsed);
        return null;
    }

    internal void Tick(TimeSpan now)
    {
        if (resizeEnd <= now)
        {
            resizeEnd = null;
            Emit(resize!);
        }
        foreach (var hold in holds)
            if (hold.Due <= now && Emit(hold.Signal) && hold.Signal.Button.Length != 0)
                suppress.Add(hold.Signal.Button);
        holds.RemoveAll(h => h.Due <= now);
        if (clickEnd <= now)
        {
            clickEnd = null;
            Emit(new("hotspot", X: clickPoint.X, Y: clickPoint.Y));
        }
    }

    internal void Resize(TimeSpan now, double width, double height)
    {
        Emit(new("resize", Button:"changing", X:width, Y:height));
        resize = new("resize", Button:"finished", X:width, Y:height);
        if (subscriptions.Any(t => t.Matches(resize))) resizeEnd = now + TimeSpan.FromMilliseconds(250);
    }

    internal void Blur()
    {
        CancelPresses();
        Emit(new("focus", Button:"lost"));
    }

    // Very large finite values are legal project data. Saturate rather
    // than overflow TimeSpan when scheduling a deadline.
    private static TimeSpan After(TimeSpan now, double seconds) =>
        seconds >= (TimeSpan.MaxValue - now).TotalSeconds ? TimeSpan.MaxValue : now + TimeSpan.FromSeconds(seconds);

    private bool Hold(TimeSpan now, string key, string button)
    {
        bool started = false;
        foreach (var t in subscriptions)
        {
            if (t.Kind != "long_press") continue;
            TriggerSignal signal = new("long_press", key, button, Elapsed:t.EffectiveHoldSeconds);
            if (!t.Matches(signal) || holds.Any(h => h.Signal == signal)) continue;
            holds.Add((After(now, t.EffectiveHoldSeconds), signal));
            started = true;
        }
        return started;
    }

    internal void Release(WindowInput input)
    {
        if (input.Action == WindowAction.KeyUp)
        {
            string key = TriggerKeys.From(input);
            keys.Remove(key);
            holds.RemoveAll(h => h.Signal.Keys == key);
        }
        if (input.Action == WindowAction.Release)
            holds.RemoveAll(h => h.Signal.Button == Button(input));
    }

    internal bool Key(WindowInput input, TimeSpan now)
    {
        string key = TriggerKeys.From(input);
        if (input.Repeat || key == "None" || !keys.Add(key)) return false;
        bool handled = Hold(now, key, "");
        if (input.Control && !input.Shift && !input.Alt && !input.Win && key is "C" or "V" or "X")
            handled |= Emit(new("clipboard", Button:key == "C" ? "copy" : key == "V" ? "paste" : "cut"));

        // The modifier might have gone down before this scene was entered.
        var chord = new HashSet<string>(keys);
        if (input.Control) chord.Add("Ctrl");
        if (input.Shift) chord.Add("Shift");
        if (input.Alt) chord.Add("Alt");
        if (input.Win) chord.Add("Win");
        if (chord.Count <= 8 && string.Join('+', chord) is { Length: <= 160 } text)
            handled |= Emit(new("key", TriggerKeys.Chord(text)));
        if (chord.Count != 1) sequence.Clear();
        else if (sequences.Length != 0)
        {
            sequence.Add(key);
            if (sequence.Count > sequences.Max(s => s.Length)) sequence.RemoveAt(0);
            foreach (var pattern in sequences)
                if (sequence.TakeLast(pattern.Length).SequenceEqual(pattern))
                    handled |= Emit(new("sequence", string.Join(',', pattern)));
        }
        return handled;
    }

    private static string Button(WindowInput input) => input.MiddleButton ? "middle" : input.RightButton ? "right" : "left";

    internal bool Mouse(WindowInput input, TimeSpan now, double x, double y)
    {
        Vector2 point = new((float)x, (float)y);
        string button = Button(input);
        switch (input.Action)
        {
            case WindowAction.PointerLeave:
                pointer = null;
                return Emit(new("pointer_leave"));
            case WindowAction.Move:
                if (point == pointer) return false;
                foreach (var path in paths.Values)
                    if (path.Count < 512 && Vector2.DistanceSquared(point, path[^1]) >= 4) path.Add(point);
                var old = pointer;
                pointer = point;
                return Emit(new("pointer_move", X:x, Y:y)) |
                    Emit(new("pointer_enter_zone", X:x, Y:y, PreviousX:old?.X, PreviousY:old?.Y));
            case WindowAction.Wheel when input.Steps != 0:
                return Emit(new("wheel", Button:input.Steps > 0 ? "up" : "down"));
            case WindowAction.Press:
                Hold(now, "", button);
                if (subscriptions.Any(t => t.Kind == "gesture" && t.EffectiveMouseButton == button))
                    paths[button] = [point];
                return false;
            case WindowAction.Release:
                if (suppress.Remove(button)) { paths.Remove(button); return true; }
                if (paths.Remove(button, out var points))
                {
                    if (points[^1] != point) points.Add(point);
                    if (MouseGesture.Identify(points) is { } gesture && Emit(new("gesture", gesture, button))) return true;
                }
                // A matching double click wins over the single hotspot. Delay
                // only the latter, never sleep on the SDL event thread.
                if (clicks.Remove(button, out var last) && Vector2.DistanceSquared(point,last.Point) <= 16 &&
                    Emit(new("double_click", Button:button, X:x, Y:y, Elapsed:(now-last.Time).TotalMilliseconds)))
                {
                    if (button == "left") clickEnd = null;
                    return true;
                }
                double delay = 0;
                foreach (var t in subscriptions)
                    if (t.Kind == "double_click" && t.EffectiveMouseButton == button)
                        delay = Math.Max(delay, t.EffectiveDoubleClickMilliseconds);
                if (delay > 0)
                {
                    clicks[button] = (now, point);
                    var single = new TriggerSignal("hotspot", X:x, Y:y);
                    if (button == "left" && subscriptions.Any(t => t.Matches(single)))
                    {
                        clickPoint = point;
                        clickEnd = After(now, delay / 1000);
                        return true;
                    }
                    return false;
                }
                return button == "left" && Emit(new("hotspot", X:x, Y:y));
            default: return false;
        }
    }
}
