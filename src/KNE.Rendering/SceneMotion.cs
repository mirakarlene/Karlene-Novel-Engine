// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using KNE.Graphics.Abstractions;

namespace KNE.Rendering;

// Explicit samples are seekable. With no sample use the settled WPF pose.
// During playback each command has its own age, independent of the dialogue.
public readonly record struct SceneMotion(VisualMotion Background, VisualMotion Character,
    SceneCamera Camera, TimeSpan Elapsed)
{
    internal readonly record struct Ages(double Background, double Character, double Camera,
        double BackgroundAnimation, double CharacterAnimation, double Shake, double Flash);
    internal Ages? Channels { get; init; }

    internal static double Tween(double start, double end, double duration, double age)
    {
        if (duration <= 0 || age >= duration) return end;
        double t = age / duration;
        double eased = t < .5 ? 4*t*t*t : 1 - 4*(1-t)*(1-t)*(1-t);
        return start + (end - start) * eased;
    }

    private static double Shake(SceneShake shake, double age)
    {
        if (age >= shake.Duration || shake.Amount <= 0) return 0;
        // Twelve linear segments alternate sign. The last one returns
        // to the origin instead of completing another full oscillation.
        double step = age / shake.Duration * 12;
        int i = (int)step;
        double from = (i % 2 == 0 ? -1 : 1) * shake.Amount;
        return from + ((i == 11 ? 0 : -from) - from) * (step-i);
    }

    internal static ImmutableArray<Draw> Project(SceneContent scene, SceneTheme theme, SceneMotion? sample = null)
    {
        var target = scene.Visuals;
        double time = sample?.Elapsed.TotalSeconds ?? 0;
        ArgumentOutOfRangeException.ThrowIfNegative(time);
        bool animate = sample.HasValue && theme.Animate && target.Scene?.Settings.EffectsQuality != "low";
        bool effects = animate && theme.PostProcessing && target.Scene?.Settings.PostProcessing != false;
        double age = animate ? time : double.PositiveInfinity;
        var ages = animate && sample?.Channels is { } channels ? channels : new Ages(age,age,age,age,age,age,age);
        var camera = target.Camera;
        double zoom = Tween(sample?.Camera.Zoom ?? 1, camera.Zoom, camera.Duration, ages.Camera);
        double offsetX = 640 * (1-zoom) + Tween(sample?.Camera.X ?? 0, camera.X, camera.Duration, ages.Camera);
        double offsetY = 360 * (1-zoom) + Tween(sample?.Camera.Y ?? 0, camera.Y, camera.Duration, ages.Camera);
        if (effects) offsetX += Shake(target.Shake, ages.Shake);
        if (!double.IsFinite(zoom) || zoom <= 0) throw new InvalidDataException("Camera zoom");

        Rect Transform(Rect r) => new(r.X * zoom + offsetX, r.Y * zoom + offsetY, r.Width * zoom, r.Height * zoom);
        var commands = scene.Commands;
        ImmutableArray<Draw>.Builder? changed = null;
        for (int i = 0; i < commands.Length; i++)
        {
            var draw = commands[i];
            var r = draw.Bounds;
            switch (draw.Layer)
            {
                case "timer" when target.GlobalTimer is { } timer:
                    var clock = TimeSpan.FromSeconds(Math.Max(0,time - timer.StartSeconds));
                    string value = timer.Format == "mm:ss:fff"
                        ? FormattableString.Invariant($"{(long)clock.TotalMinutes:D2}:{clock.Seconds:D2}:{clock.Milliseconds:D3}")
                        : FormattableString.Invariant($"{(long)clock.TotalHours:D2}:{clock.Minutes:D2}:{clock.Seconds:D2}");
                    draw = draw with { Paint = ((Text)draw.Paint) with { Value = value, Length = value.Length } };
                    break;
                case "flash":
                    if (effects && ages.Flash < target.Flash.Duration)
                        draw = draw with { Opacity = 1 - ages.Flash / target.Flash.Duration };
                    break;
                case "base":
                case "theme":
                    draw = draw with { Bounds = Transform(r) };
                    break;
                case "pattern":
                    var pattern = (Pattern)draw.Paint;
                    double phase = animate ? time * theme.Backdrop!.Speed / 12 % 1 : 0;
                    draw = draw with { Bounds = Transform(r), Paint = pattern with { Phase = phase } };
                    break;
                case "background":
                case "sprite":
                    bool sprite = draw.Layer == "sprite";
                    var to = sprite ? target.CharacterMotion : target.BackgroundMotion;
                    var from = sprite ? sample?.Character : sample?.Background;
                    double moveAge = sprite ? ages.Character : ages.Background;
                    double x = Tween(from?.X ?? 0, to.X, to.Duration, moveAge);
                    double y = Tween(from?.Y ?? 0, to.Y, to.Duration, moveAge);
                    var animation = sprite ? target.CharacterAnimation : target.BackgroundAnimation;
                    double elapsed = sprite ? ages.CharacterAnimation : ages.BackgroundAnimation;
                    double t = animation.Duration <= 0 ? 1 : Math.Min(1, elapsed / animation.Duration);
                    // Scale and rotate around the local image centre, then
                    // translate, then apply the parent camera. Clip last.
                    switch (animation.Kind)
                    {
                        case "fade_in": draw = draw with { Opacity = t }; break;
                        case "fade_out": draw = draw with { Opacity = 1-t }; break;
                        case "rotate":
                            draw = draw with { Paint = ((Image)draw.Paint) with { Angle = t * animation.Amount } };
                            break;
                        case "pulse":
                            double scale = 1 + (Math.Clamp(animation.Amount,.05,10)-1) * (1-Math.Abs(2*t-1));
                            r = new(r.X + r.Width*(1-scale)/2, r.Y + r.Height*(1-scale)/2, r.Width*scale, r.Height*scale);
                            break;
                        case "none": break;
                        default: throw new NotSupportedException("animation: " + animation.Kind);
                    }
                    draw = draw with { Bounds = Transform(r with { X = r.X + x, Y = r.Y + y }) };
                    break;
                default:
                    if (!draw.Layer.StartsWith("main:", StringComparison.Ordinal)) continue;
                    // Main belongs to the camera. Overlay, title, dialogue,
                    // watermark and timer stay in untransformed stage units.
                    var clip = Transform(draw.Clip);
                    double left = Math.Clamp(clip.X,0,1280), top = Math.Clamp(clip.Y,0,720);
                    draw = draw with
                    {
                        Bounds = Transform(r),
                        Clip = new(left,top, Math.Max(0, Math.Min(1280,clip.X+clip.Width)-left),
                            Math.Max(0,Math.Min(720,clip.Y+clip.Height)-top)),
                        Paint = zoom == 1 ? draw.Paint : draw.Paint switch
                        {
                            Text label => label with { Size = label.Size*zoom,
                                Spans = [.. label.Spans.Select(span => span with { Size = span.Size*zoom })] },
                            Rectangle box => box with { Radius = box.Radius*zoom, Thickness = box.Thickness*zoom },
                            _ => draw.Paint
                        }
                    };
                    break;
            }
            if (draw != commands[i]) (changed ??= commands.ToBuilder())[i] = draw;
        }
        return changed?.MoveToImmutable() ?? commands;
    }
}
