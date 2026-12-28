// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE.Editing;

// Pointer positions are always in project units. A live drag is an overlay:
// saves, history and the other view can only see the last committed position.
public sealed class LayoutGesture(double x, double y, double width, double height, double startX, double startY)
{
    public (double X, double Y) Position { get; private set; } = (x, y);

    public void Move(double pointerX, double pointerY) =>
        Position = Clamp(x + (pointerX - startX), y + (pointerY - startY), width, height);

    public static (double X, double Y) Clamp(double x, double y, double width, double height) =>
        (Math.Clamp(x, 0, 1280 - width), Math.Clamp(y, 0, 720 - height));
}
