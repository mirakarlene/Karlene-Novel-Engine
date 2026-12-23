// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static class TypographySample
{
    internal static DrawingFrame Create()
    {
        Rect full = new(0, 0, 1280, 720);
        Text Label(string value) => new(value, "Segoe UI", "ru", 28, 400, 0xfff8f6ff, []);
        const string reveal = "A  e\u0301  Z";
        return new(default, new(0, 0, 1, 1), default, FramePlan.Compose([
            new(full, full, new Rectangle(0xff181228)),
            new(new(80, 65, 1120, 60), full, Label("Мира   KNE   e\u0301   שלום   ☃   \U0010ffff")),
            new(new(80, 155, 425, 150), full, Label("Строка для проверки переноса слов в узкой области. И ещё одна строка.")),
            new(new(80, 365, 460, 60), full, Label(reveal)),
            new(new(80, 440, 460, 60), full, Label(reveal) with { Start = 3, Length = 2 }),
            new(new(715, 350, 400, 135), new(755, 350, 270, 135), new Rectangle(0xffffc465, 12)),
            new(new(755, 390, 270, 60), new(755, 390, 270, 60),
                Label("Текст с отсечением по границе") with { Argb = 0xff181228 })
        ], ResourceTable.Empty)) { Width = 1280, Height = 720 };
    }
}
