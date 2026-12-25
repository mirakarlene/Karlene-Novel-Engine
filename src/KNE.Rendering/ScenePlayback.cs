// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;

namespace KNE.Rendering;

[Flags]
public enum FrameChange { None = 0, Content = 1, Geometry = 2, Time = 4, Repaint = 8 }

// One owner and one monotonic clock per window. Replacing the GPU surface
// does not require restarting a session or running any gameplay command.
public sealed class ScenePlayback(SceneSession session, IDrawingTarget target, int framesPerSecond,
    TimeSpan initialPlayTime = default, ITextMetrics? typography = null, ISceneDialogue? dialogue = null) : IDisposable
{
    private readonly SceneSurface surface = new(session, target, typography, dialogue);
    public PresentedDialogue? Dialogue => surface.Dialogue;
    public InlineTarget? TargetAt(double x, double y) =>
        Dialogue is { } lease && shown?.Id == lease.Id && typography != null
            ? surface.Content?.TargetAt(shown,typography,x,y) : null;
    private FrameSchedule schedule = new(framesPerSecond);

    // Updating the cadence must not reset the story or animation clock.
    public void SetFrameRate(int fps)
    {
        schedule = new(fps);
        repaint = true;
    }
    private PresentedState? last;
    private SceneResources? resources;
    private SceneTheme? theme;
    private GameViewport viewport;
    private string draft = "";
    private TimeSpan previous, clock, published;
    private bool suspended, repaint = true;
    private Tracks tracks = new();
    private DrawingFrame? shown;
    private SceneVisit? visit;
    private SceneResources? shownResources;
    private VisitTransition? transition;
    public bool InTransition => transition != null;

    // Skip changes only the presentation. Repeated input cannot finish
    // a second time or advance the story on behalf of the player.
    public bool SkipTransition()
    {
        if (transition == null) return false;
        transition = null;
        repaint = true;
        return true;
    }

    private void ResetPictures()
    {
        if (shown?.Transition != null) surface.ReleaseTransition();
        transition = null;
        shown = null;
        visit = null;
        shownResources = null;
    }
    public FrameChange Changes { get; private set; }
    public TimeSpan PlayTime => initialPlayTime + clock;
    public TimeSpan? Deadline { get; private set; }
    public long Missed => schedule.Missed;

    public bool Render(TimeSpan now, GameViewport view, SceneTheme style, SceneResources assets,
        bool paused = false, string input = "", bool restored = false)
    {
        if (now < previous) throw new ArgumentOutOfRangeException(nameof(now));
        var state = session.Current;
        bool hidden = view.Width <= 0 || view.Height <= 0;
        bool freeze = paused || hidden;
        if (!suspended) clock += now - previous;
        previous = now;
        Changes = FrameChange.None;
        Deadline = null;
        if (state == null || state.Generation != last?.Generation || state.ReturnToMenu) ResetPictures();
        if (state == null || hidden)
        {
            surface.SuspendDialogue();
            suspended = true;
            repaint = true;
            return false;
        }
        if (state.Generation != last?.Generation)
        {
            clock = TimeSpan.Zero;
            tracks = new();
        }
        if (last == null || state.Generation != last.Generation || state.Version != last.Version)
        {
            tracks.Change(last?.Generation == state.Generation ? last.Snapshot.Visuals : SceneSnapshot.Empty,
                state.Snapshot.Visuals, clock.TotalSeconds);
            published = clock;
        }
        if (!ReferenceEquals(last,state) || style != theme || !ReferenceEquals(assets,resources) || draft != input || surface.DialogueChanged)
            Changes |= FrameChange.Content;
        if (viewport != view) Changes |= FrameChange.Geometry;
        if (restored || repaint || suspended != freeze) Changes |= FrameChange.Repaint;
        suspended = freeze;
        // A restored play counter advances the HUD without skipping fresh
        // motion commands in this presentation generation.
        var sample = tracks.Sample(clock) with { Elapsed = PlayTime };
        var elapsed = clock - published;
        if (!style.Animate) SkipTransition();
        var mix = transition?.Sample(clock);
        if (transition != null && mix == null) SkipTransition();
        if (repaint) Changes |= FrameChange.Repaint;
        bool moving = !freeze && !state.ReturnToMenu &&
            (mix != null || Moving(state.Snapshot, style, assets, sample, elapsed));
        bool due = schedule.Request(now, state.Generation, state.Version, view, assets.Revision,
            moving, Changes != FrameChange.None);
        if (moving) Deadline = schedule.Deadline;
        if (!due) return false;
        if (Changes == FrameChange.None) Changes = FrameChange.Time;

        // A failed or superseded submission must be retried even in a static
        // window. No delivery acknowledgement, audio or timer action occurs here.
        repaint = true;
        last = state;
        theme = style;
        resources = assets;
        viewport = view;
        draft = input;
        if (restored) surface.SuspendDialogue();
        var frame = surface.PrepareSnapshot(state,view,elapsed,style,assets,input,sample);
        if (frame == null) return false;
        var next = state.Snapshot.Visuals.Scene;
        var active = transition;
        if (state.ReturnToMenu || next == null)
        {
            active = null;
            mix = null;
        }
        else if (shown != null && style.Animate && (next.Visit != visit?.Visit || next.Exited != visit?.Exited))
        {
            // Use the last successful composite, including a partially
            // completed transition. Resize/repaint is not a new visit.
            active = VisitTransition.Begin(visit,next,shown,frame,clock,shownResources!,assets);
            mix = active?.Sample(clock);
        }
        var result = mix == null ? frame : frame with { Transition = mix };
        if (!surface.TryPresent(frame,result)) return false;
        transition = active;
        if (active != null && !freeze) Deadline = schedule.Deadline;
        if (!state.ReturnToMenu)
        {
            shown = result;
            shownResources = assets;
            visit = next;
        }
        repaint = false;
        return true;
    }

    private static bool Moving(RuntimeSnapshot snapshot, SceneTheme theme, SceneResources assets,
        SceneMotion sample, TimeSpan elapsed)
    {
        var scene = snapshot.Visuals;
        var story = snapshot.Story;
        if (theme.Animate && story.TextEffect is { } effect && (effect.Loop || elapsed.TotalSeconds * effect.Speed < 1)) return true;
        if (scene.GlobalTimer is { Visible: true } ||
            story.ChoiceTimer is { Display: "bar" or "numeric" } timer && timer.RemainingSeconds > elapsed.TotalSeconds ||
            story.Reveal != null && story.RemainingSeconds > elapsed.TotalSeconds) return true;
        if (scene.ShaderSuppressions.IsEmpty)
        {
            foreach (var shader in scene.Shaders)
                if (assets.Programs.TryGetValue(SceneResources.Key(shader), out var program) && !program.Identity && program.UsesTime) return true;
        }
        if (!theme.Animate || scene.Scene?.Settings.EffectsQuality == "low") return false;
        if (!scene.BackgroundsCleared && theme.BackgroundImage == null && theme.Backdrop is { Speed: > 0 } &&
            theme.UsesDefault(snapshot.Window.Background)) return true;

        var age = sample.Channels!.Value;
        return age.Camera < scene.Camera.Duration ||
            scene.Character != null && (age.Character < scene.CharacterMotion.Duration ||
                scene.CharacterAnimation.Kind != "none" && age.CharacterAnimation < scene.CharacterAnimation.Duration) ||
            !scene.BackgroundsCleared && scene.Background != null && (age.Background < scene.BackgroundMotion.Duration ||
                scene.BackgroundAnimation.Kind != "none" && age.BackgroundAnimation < scene.BackgroundAnimation.Duration) ||
            theme.PostProcessing && scene.Scene?.Settings.PostProcessing != false &&
                (scene.Shake.Amount > 0 && age.Shake < scene.Shake.Duration ||
                 scene.Flash.Version > 0 && age.Flash < scene.Flash.Duration);
    }

    // Every command carries a version. An interrupted tween starts at its
    // current value, while unchanged channels keep their original start time.
    private sealed class Tracks
    {
        private VisualMotion background = new(), character = new();
        private SceneCamera camera = new();
        private double bg, actor, lens, bgEffect, actorEffect, shake, flash;

        internal void Change(SceneSnapshot old, SceneSnapshot next, double time)
        {
            static VisualMotion At(VisualMotion from, VisualMotion to, double age) =>
                new(SceneMotion.Tween(from.X,to.X,to.Duration,age), SceneMotion.Tween(from.Y,to.Y,to.Duration,age));
            if (next.BackgroundMotion != old.BackgroundMotion)
            {
                background = At(background, old.BackgroundMotion, time-bg);
                bg = time;
            }
            if (next.CharacterMotion != old.CharacterMotion)
            {
                character = At(character, old.CharacterMotion, time-actor);
                actor = time;
            }
            if (next.Camera != old.Camera)
            {
                var to = old.Camera;
                double Interpolate(double a, double b) => SceneMotion.Tween(a,b,to.Duration,time-lens);
                camera = new(Interpolate(camera.Zoom,to.Zoom), Interpolate(camera.X,to.X), Interpolate(camera.Y,to.Y));
                lens = time;
            }
            if (next.BackgroundAnimation != old.BackgroundAnimation) bgEffect = time;
            if (next.CharacterAnimation != old.CharacterAnimation) actorEffect = time;
            if (next.Shake != old.Shake) shake = time;
            if (next.Flash != old.Flash) flash = time;
        }

        internal SceneMotion Sample(TimeSpan clock)
        {
            double t = clock.TotalSeconds;
            return new(background,character,camera,clock)
            {
                Channels = new(t-bg,t-actor,t-lens,t-bgEffect,t-actorEffect,t-shake,t-flash)
            };
        }
    }

    public void Dispose()
    {
        ResetPictures();
        surface.Dispose();
    }
}
