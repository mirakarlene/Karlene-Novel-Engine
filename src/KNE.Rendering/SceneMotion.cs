// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using KNE.Graphics.Abstractions;

namespace KNE.Rendering;

// The host owns the start sample and its clock. A later dialogue or a
// repaint must not restart a tween. No sample means the settled pose.
public readonly record struct SceneMotion(VisualMotion Background, VisualMotion Character,
    SceneCamera Camera, TimeSpan Elapsed)
{
    internal static ImmutableArray<Draw> Project(SceneContent scene, SceneMotion? sample = null)
    {
        if (sample is { } motion) ArgumentOutOfRangeException.ThrowIfLessThan(motion.Elapsed, TimeSpan.Zero);
        var target = scene.Visuals;
        var camera = target.Camera;
        double zoom = Tween(sample?.Camera.Zoom, camera.Zoom, camera.Duration);
        double offsetX = 640 * (1-zoom) + Tween(sample?.Camera.X, camera.X, camera.Duration);
        double offsetY = 360 * (1-zoom) + Tween(sample?.Camera.Y, camera.Y, camera.Duration);
        if (!double.IsFinite(zoom) || zoom <= 0) throw new InvalidDataException("Camera zoom");

        var commands = scene.Commands;
        for (int i = 0; i < commands.Length; i++)
        {
            Draw draw = commands[i];
            if (draw.Layer is not ("background" or "sprite" or "base")) continue;
            bool sprite = draw.Layer == "sprite";
            var to = sprite ? target.CharacterMotion : target.BackgroundMotion;
            var from = sprite ? sample?.Character : sample?.Background;
            double x = draw.Layer == "base" ? 0 : Tween(from?.X, to.X, to.Duration);
            double y = draw.Layer == "base" ? 0 : Tween(from?.Y, to.Y, to.Duration);
            var r = draw.Bounds;
            var projected = new Rect((r.X+x)*zoom + offsetX, (r.Y+y)*zoom + offsetY, r.Width*zoom, r.Height*zoom);
            if (projected != r) commands = commands.SetItem(i, draw with { Bounds = projected });
        }
        return commands;

        double Tween(double? initial, double final, double seconds)
        {
            if (initial == null || seconds <= 0) return final;
            double t = Math.Min(1, sample!.Value.Elapsed.TotalSeconds / seconds);
            // Match the WPF camera's cubic ease-in-out, without a UI clock.
            double eased = t < .5 ? 4*t*t*t : 1 - 4*(1-t)*(1-t)*(1-t);
            return initial.Value + (final - initial.Value) * eased;
        }
    }
}
