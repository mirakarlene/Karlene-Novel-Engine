// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

#if KNE_NATIVE_PLAYER
using Point = System.Numerics.Vector2;
#else
using System.Windows;
#endif

namespace KNE;

internal static class MouseGesture
{
    internal static string? Identify(IReadOnlyList<Point> points)
    {
        if (points.Count < 3) return null;
        var endToEnd = points[^1] - points[0];
        static double Length(double x, double y) => Math.Sqrt(x * x + y * y);
        double distance = Length(endToEnd.X, endToEnd.Y), length = 0;
        for (int index = 1; index < points.Count; index++)
        {
            var step = points[index] - points[index - 1];
            length += Length(step.X, step.Y);
        }
        if (distance >= 40 && length <= distance * 1.25)
        {
            if (Math.Abs(endToEnd.X) >= Math.Abs(endToEnd.Y) * 1.6) return endToEnd.X > 0 ? "right" : "left";
            if (Math.Abs(endToEnd.Y) >= Math.Abs(endToEnd.X) * 1.6) return endToEnd.Y > 0 ? "down" : "up";
        }
        if (points.Count < 9) return null;
        double minX = points.Min(p => p.X), maxX = points.Max(p => p.X);
        double minY = points.Min(p => p.Y), maxY = points.Max(p => p.Y);
        double width = maxX - minX, height = maxY - minY;
        double diameter = Math.Min(width, height);
        if (diameter < 28 || Math.Max(width, height) > diameter * 1.7 || distance > diameter * .33)
            return null;
        double cx = (minX + maxX) / 2, cy = (minY + maxY) / 2;
        double rotation = 0, totalTurn = 0;
        for (int index = 1; index < points.Count; index++)
        {
            double ax = points[index - 1].X - cx, ay = points[index - 1].Y - cy;
            double bx = points[index].X - cx, by = points[index].Y - cy;
            if (Length(ax, ay) < diameter * .2 || Length(bx, by) < diameter * .2) return null;
            double angle = Math.Atan2(ax * by - ay * bx, ax * bx + ay * by) * (180 / Math.PI);
            rotation += angle;
            totalTurn += Math.Abs(angle);
        }
        return Math.Abs(rotation) is >= 295 and <= 425 && Math.Abs(rotation) >= totalTurn * .75 ? "circle" : null;
    }
}
