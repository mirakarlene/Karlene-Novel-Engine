// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_EDITOR_SDL
namespace KNE.Editor.Sdl;

internal readonly record struct Size(double Width,double Height);
internal readonly record struct Point(double X,double Y);
#else
using System.Windows;
namespace KNE;
#endif

internal sealed class Bubble
{
    internal double X, Y, Radius, Speed, Drift, Vx, Vy;
}

/// <summary>Deterministic bounded motion independent of the UI clock.</summary>
internal sealed class BubbleField
{
    internal IReadOnlyList<Bubble> Bubbles => bubbles;
    private readonly List<Bubble> bubbles = [];
    private Size size;
    private double phase;
    internal void Resize(Size next)
    {
        if (next.Width <= 0 || next.Height <= 0 || !double.IsFinite(next.Width) || !double.IsFinite(next.Height)) return;
        if (bubbles.Count == 0)
        {
            var random = new Random(0x4B4E45);
            for (int i = 0; i < 30; i++) bubbles.Add(new() { X = random.NextDouble() * next.Width, Y = random.NextDouble() * next.Height, Radius = 12 + random.NextDouble() * 34, Speed = 5 + random.NextDouble() * 12, Drift = random.NextDouble() * Math.Tau });
        }
        else if (size.Width > 0 && size != next)
            foreach (var bubble in bubbles) { bubble.X *= next.Width / size.Width; bubble.Y *= next.Height / size.Height; }
        size = next;
    }
    internal void Step(double seconds, Size next, Point? pointer)
    {
        if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        Resize(next); if (size.Width <= 0 || size.Height <= 0) return;
        double dt = Math.Min(.05, seconds); phase = (phase + dt) % Math.Tau;
        foreach (var bubble in bubbles)
        {
            double damping = Math.Exp(-2.5 * dt); bubble.Vx *= damping; bubble.Vy *= damping;
            if (pointer is { } point && double.IsFinite(point.X) && double.IsFinite(point.Y))
            {
                double dx = bubble.X - point.X, dy = bubble.Y - point.Y, distance = Math.Sqrt(dx * dx + dy * dy), reach = 100 + bubble.Radius;
                if (distance < reach)
                {
                    if (distance < .001) { dx = Math.Cos(bubble.Drift); dy = Math.Sin(bubble.Drift); distance = 1; }
                    double force = 250 * (1 - distance / reach) * dt;
                    bubble.Vx = Math.Clamp(bubble.Vx + dx / distance * force, -90, 90); bubble.Vy = Math.Clamp(bubble.Vy + dy / distance * force, -90, 90);
                }
            }
            bubble.X += (Math.Sin(phase + bubble.Drift) * 5 + bubble.Vx) * dt;
            bubble.Y += (-bubble.Speed + bubble.Vy) * dt;
            if (bubble.Y < -bubble.Radius) bubble.Y = size.Height + bubble.Radius;
            if (bubble.Y > size.Height + bubble.Radius) bubble.Y = -bubble.Radius;
            if (bubble.X < -bubble.Radius) bubble.X = size.Width + bubble.Radius;
            if (bubble.X > size.Width + bubble.Radius) bubble.X = -bubble.Radius;
        }
    }
}
