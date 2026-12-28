// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

// One set of design coordinates for the project editor and the independent
// player. Hosts resolve placeholders and availability against their session.
public sealed record DefaultMenu(string Id, string Type, string Text, double X, double Y,
    double Width, double Height, double FontSize = 18, double Opacity = 1, int Order = 0)
{
    public string Action => Type == "button" ? Id : "none";

    public static IEnumerable<DefaultMenu> Items(double titleSize = 44, double subtitleSize = 16)
    {
        yield return new("surface", "panel", "Фон панели", 404, 76, 472, 560, Opacity: .85);
        yield return new("title", "text", "{{title}}", 450, 112, 380, 116, titleSize);
        yield return new("subtitle", "text", "{{subtitle}}", 450, 232, 380, 44, subtitleSize);
        yield return Button("start", "{{start_label}}", 0);
        yield return Button("continue", "{{continue_label}}", 1);
        yield return Button("settings", "Настройки", 2);
        yield return Button("saves", "Сохранения", 3);
        yield return Button("exit", "{{exit_label}}", 4);
    }

    private static DefaultMenu Button(string id, string label, int order) =>
        new(id, "button", label, 450, 300 + 58 * order, 380, 46, Order: order);
}
