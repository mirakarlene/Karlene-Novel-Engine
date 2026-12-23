// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;

namespace KNE.Rendering;

public static class SceneTransitions
{
    // Match the project's edge names, which describe the edge of entry
    // rather than the direction of travel for movein/easein.
    private static readonly Dictionary<string,(string,string)> Directions = BuildDirections();

    private static Dictionary<string,(string,string)> BuildDirections()
    {
        // Resolve once, without building candidate names on each animation tick.
        var result = new Dictionary<string,(string,string)>(StringComparer.Ordinal);
        foreach (var direction in new[] { "left","right","up","down" })
            foreach (var effect in new[] { "wipe","slide","slideaway","push" })
                result.Add(effect+direction,(effect,direction));
        foreach (var (edge,outer,inner) in new[] { ("left","left","right"),("right","right","left"),
                     ("top","up","down"),("bottom","down","up") })
        {
            result.Add("movein"+edge,("slide",inner));
            result.Add("moveout"+edge,("slideaway",outer));
            result.Add("easein"+edge,("easein",inner));
            result.Add("easeout"+edge,("easeout",outer));
        }
        return result;
    }

    public static (string Effect,string Direction) Resolve(string name)
    {
        if (Directions.TryGetValue(name,out var preset)) return preset;
        return name switch
        {
            "move" => ("slide","left"), "ease" => ("easein","left"),
            "irisin" => ("iris","in"), "irisout" => ("iris","out"),
            "fade" or "dissolve" => (name,"left"),
            "pixellate" or "blinds" or "squares" or "hpunch" or "vpunch" or
                "zoomin" or "zoomout" or "zoominout" => (name,""),
            _ => throw new InvalidDataException("Unknown transition: " + name)
        };
    }

    // One two-picture transition, also used by the menu. A scene's
    // independent exit and entry envelopes are resolved separately below.
    public static FrameTransition Between(DrawingFrame? from, DrawingFrame? to, string name, double progress)
    {
        if (progress is not (>= 0 and <= 1)) throw new ArgumentOutOfRangeException(nameof(progress));
        var (effect,direction) = Resolve(name);
        double t = progress;
        double x = direction == "left" ? -1 : direction == "right" ? 1 : 0;
        double y = direction == "up" ? -1 : direction == "down" ? 1 : 0;
        bool reverse = effect is "slideaway" or "easeout" or "zoomout" || direction == "out";
        var back = new TransitionPlane(reverse ? to : from);
        var front = new TransitionPlane(reverse ? from : to);
        static Rect Center(double size) => new((1-size)/2,(1-size)/2,size,size);
        switch (effect)
        {
            case "fade":
                return new(null,new(t < .5 ? from : to) { Opacity = Math.Abs(2*t-1) },t);
            case "dissolve":
                front = front with { Opacity = t };
                break;
            case "wipe":
            case "iris":
                Rect clip = direction switch
                {
                    "left" => new(1-t,0,t,1), "right" => new(0,0,t,1),
                    "up" => new(0,1-t,1,t), "down" => new(0,0,1,t),
                    _ => Center(reverse ? 1-t : t)
                };
                front = front with { Clips = [clip] };
                break;
            case "slide": case "slideaway": case "easein": case "easeout": case "push":
                double travel = effect is "easein" or "easeout" ? (1-Math.Cos(Math.PI*t))/2 : t;
                double offset = reverse ? travel : travel-1;
                front = front with { Bounds = new(x*offset,y*offset,1,1) };
                if (effect == "push") back = back with { Bounds = new(x*t,y*t,1,1) };
                break;
            case "zoomin": case "zoomout": case "zoominout":
                front = front with { Bounds = Center(reverse ? 1-t : t) };
                if (effect == "zoominout") back = back with { Bounds = Center(1-t) };
                break;
            case "blinds": case "squares":
                front = front with { TileRows = effect == "blinds" ? 1 : 8 };
                break;
            case "hpunch": case "vpunch":
                double shake = Math.Sin(t*Math.Tau*2)*(1-t)/40;
                front = front with { Bounds = effect == "hpunch"
                    ? new(shake*720/1280,0,1,1) : new(0,shake,1,1) };
                break;
            case "pixellate":
                int stage = Math.Min(12,(int)(t*13));
                return new(null,new(stage <= 6 ? from : to) { PixelBlock = 1 << Math.Min(stage,12-stage) },t);
        }
        return new(back,front,t);
    }
}

// Immutable descriptions survive resize and device loss. Only the local
// presentation clock advances. No new game publication is synthesized.
internal sealed class VisitTransition(DrawingFrame? previous, DrawingFrame current, TimeSpan start,
    TransitionSnapshot exit, TransitionSnapshot entry, ProgramAsset? outgoing, ProgramAsset? incoming)
{
    internal static VisitTransition? Begin(SceneVisit? before, SceneVisit after, DrawingFrame previous,
        DrawingFrame current, TimeSpan start, SceneResources prior, SceneResources next)
    {
        static TransitionSnapshot Active(TransitionSnapshot? value)
        {
            if (value == null || value.Kind == "none" || value.Duration == 0) return new();
            if (!(value.Duration > 0 && value.Duration <= 3600)) throw new InvalidDataException("Transition duration");
            if (value.Kind != "custom") SceneTransitions.Resolve(value.Kind);
            return value;
        }
        static ProgramAsset? Program(TransitionSnapshot settings, SceneResources resources)
        {
            if (settings.Kind != "custom") return null;
            if (settings.Shader == null || !resources.Programs.TryGetValue(SceneResources.Key(settings.Shader),out var program)
                || !program.Identity && program.Kernel == null)
                throw new InvalidDataException("Missing transition program: " + settings.Shader);
            return program;
        }
        var a = Active(before is { Exited: false } ? before.Settings.ExitTransition : null);
        var b = Active(after.Exited ? null : after.Settings.EntryTransition);
        if (a.Kind == "none" && b.Kind == "none") return null;
        return new(previous,current,start,a,b,Program(a,prior),Program(b,next));
    }

    internal FrameTransition? Sample(TimeSpan clock)
    {
        // Compare integer ticks. Adding two fractional durations as
        // doubles can keep the transition alive one frame past the deadline.
        long elapsed = (clock-start).Ticks;
        long split = exit.Kind == "none" ? 0 : TimeSpan.FromSeconds(exit.Duration).Ticks;
        bool entering = elapsed >= split;
        var stage = entering ? entry : exit;
        long duration = TimeSpan.FromSeconds(stage.Duration).Ticks;
        long age = entering ? elapsed-split : elapsed;
        if (stage.Kind == "none" || age >= duration) return null;
        double t = Math.Clamp((double)age/duration,0,1);
        // SceneTransitionPresenter chooses the intermediate image from
        // the exit type. Dissolve can already have revealed the next scene.
        // Once the exit is over its entire interrupted history can be
        // forgotten. Neither resize nor device recovery rewinds this clock.
        if (entering && exit.Kind != "none") previous = null;
        DrawingFrame? from = entering && exit.Kind != "none" ? exit.Kind == "dissolve" ? current : null : previous;
        if (stage.Kind is "fade" or "dissolve" or "custom")
        {
            var program = entering ? incoming : outgoing;
            if (t == 0 && !entering && previous?.Transition != null)
                return new(new(previous),null,0);
            // An interrupted entry starts over the actual composite, even
            // when an ordinary fade or custom effect starts over black.
            DrawingFrame? behind = stage.Kind == "dissolve" ? entering ? from : current :
                entering && from?.Transition != null ? from : null;
            return new(behind == null ? null : new(behind),new(entering ? current : previous)
            {
                Opacity = entering ? t : 1-t,
                Kernel = program?.Kernel, Parameters = program?.Parameters ?? []
            },t);
        }
        DrawingFrame? to = entering || entry.Kind == "none" ? current : null;
        if (!entering && stage.Kind is "hpunch" or "vpunch") to = previous;
        var mix = SceneTransitions.Between(from,to,stage.Kind,t);
        if (from?.Transition != null && entering && stage.Kind is "hpunch" or "vpunch")
            return mix with { Front = mix.Front! with { Opacity = t } };
        return mix;
    }
}
