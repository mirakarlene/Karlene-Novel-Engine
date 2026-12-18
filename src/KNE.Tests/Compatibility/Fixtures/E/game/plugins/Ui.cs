// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using System.Windows.Controls;

public sealed class Ui : IKnePlugin
{
    public void Execute(IPluginContext context)
    {
        if (context.Api.IsEditor)
            context.Api.RegisterTab(new PluginEditorTab("tab", "Проверка", () => new TextBlock { Text = "editor" }));
        if (context.Api.IsPlayer)
            context.Api.RegisterScreen(new PluginGameScreen("screen", _ => new TextBlock { Text = "player" }));
    }
}
